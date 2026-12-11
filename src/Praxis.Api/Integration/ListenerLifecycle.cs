using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Praxis.Infrastructure.Persistence.Integration;

namespace Praxis.Api.Integration;

/// <summary>
/// Which process is the fixture's listener, and how it is stopped. The discovery record belongs to the wire contract
/// and says nothing about ownership, so ownership has its own owner-private record next to it. A listener is asked to stop
/// through a file only its own fixture can hold; a process is signalled only as a last resort, and only when it can be shown
/// to be the process this fixture's driver started. A lock on the catalog proves that something holds the fixture, not what.
/// </summary>
internal static class ListenerLifecycle
{
    internal const string RecordName = "listener.json";

    internal sealed record Record(int ProcessId, string StartedAt, string Instance, string Root);

    internal static string RecordPath(FixtureRoot root) => Path.Combine(root.IntegrationDirectory, RecordName);

    internal static string StopPath(FixtureRoot root, string instance) => Path.Combine(root.IntegrationDirectory, "stop-" + instance);

    internal static bool IsInstance(string value) => value.Length == 32 && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    internal static string NewInstance() => Guid.NewGuid().ToString("N");

    /// <summary>Called by the listener before it takes the catalog. Refuses to replace the record of a running listener.</summary>
    internal static void Publish(FixtureRoot root, string instance, TimeProvider clock)
    {
        if (root.IsServed())
        {
            throw new InvalidOperationException("Another process already serves this fixture.");
        }

        // Nothing holds the fixture, so whatever a crash left behind is stale.
        File.Delete(RecordPath(root));
        File.Delete(FixtureDriver.DiscoveryFile(root));
        foreach (string leftover in Directory.EnumerateFiles(root.IntegrationDirectory, "stop-*"))
        {
            File.Delete(leftover);
        }

        FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream stream = new(RecordPath(root), options);
        JsonSerializer.Serialize(stream, new Record(Environment.ProcessId, Wire.Timestamp(clock.GetUtcNow()), instance, root.Path), Wire.Json);
    }

    /// <summary>Removes the listener's own record on the way out, and only that record.</summary>
    internal static void Retire(FixtureRoot root, string instance)
    {
        if (Read(root) is { } record && record.Instance == instance)
        {
            File.Delete(RecordPath(root));
        }

        File.Delete(StopPath(root, instance));
    }

    /// <summary>Completes when this fixture's stop file for this instance appears.</summary>
    internal static async Task WatchForStopAsync(FixtureRoot root, string instance, CancellationToken cancellationToken)
    {
        string path = StopPath(root, instance);
        while (!cancellationToken.IsCancellationRequested)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return;
            }

            try
            {
                await Task.Delay(100, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    internal static Record? Read(FixtureRoot root)
    {
        try
        {
            // A record that is linked, shared or not the user's own was not written by a listener of this fixture.
            Praxis.Infrastructure.FileSystem.PrivateDirectory.RequireFile(RecordPath(root));
            Record? record = JsonSerializer.Deserialize<Record>(File.ReadAllText(RecordPath(root)), Wire.Json);
            return record is not null && IsInstance(record.Instance) && record.Root == root.Path ? record : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Starts the listener as a child process and returns once it is serving, or kills what it started and throws.</summary>
    internal static async Task<JsonElement> StartAsync(FixtureRoot root, TimeSpan wait, CancellationToken cancellationToken)
    {
        string discovery = FixtureDriver.DiscoveryFile(root);
        if (root.IsServed())
        {
            throw new InvalidOperationException("The listener is already running.");
        }

        // A record with no process holding the fixture was left by a crash.
        File.Delete(discovery);
        File.Delete(RecordPath(root));
        string instance = NewInstance();
        ProcessStartInfo start = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in new[]
        {
            typeof(FixtureDriver).Assembly.Location, "integration", "serve", "--enable-component-listener", "--root", root.Path,
            "--discovery", discovery, "--instance", instance
        })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The listener did not start.");
        try
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(wait);
            while (!File.Exists(discovery))
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException("The listener exited while starting.");
                }

                await Task.Delay(100, timeout.Token);
            }

            // The process this call started must be the one that published: its id and the instance it was given.
            if (Read(root) is not { } record || record.ProcessId != process.Id || record.Instance != instance)
            {
                throw new InvalidOperationException("The fixture is served by a process this call did not start.");
            }

            return JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(discovery, timeout.Token));
        }
        catch
        {
            // This process was started here, so its handle is proof enough to end it.
            Terminate(process);
            if (Read(root) is { } leftover && leftover.Instance == instance)
            {
                Retire(root, instance);
                File.Delete(discovery);
            }

            throw;
        }
    }

    /// <summary>Asks the listener to stop; signals a process only after proving it is the one this fixture's driver started.</summary>
    internal static void Stop(FixtureRoot root, TimeSpan wait)
    {
        string discovery = FixtureDriver.DiscoveryFile(root);
        if (!root.IsServed())
        {
            // No process holds the fixture, so any record is stale and its process id may belong to anything.
            File.Delete(discovery);
            File.Delete(RecordPath(root));
            return;
        }

        Record record = Read(root)
            ?? throw new InvalidOperationException("A process holds this fixture that the driver did not start. It was not signalled.");
        string stop = StopPath(root, record.Instance);
        File.WriteAllBytes(stop, []);
        if (WaitUntil(() => !root.IsServed(), wait))
        {
            File.Delete(stop);
            File.Delete(discovery);
            File.Delete(RecordPath(root));
            return;
        }

        File.Delete(stop);
        if (!ProvedToBeTheListener(record))
        {
            throw new InvalidOperationException("The listener did not stop, and the process could not be shown to be it, so it was not signalled.");
        }

        using Process process = Process.GetProcessById(record.ProcessId);
        Terminate(process);
        if (!WaitUntil(() => !root.IsServed(), wait))
        {
            throw new TimeoutException("The listener did not stop.");
        }

        File.Delete(discovery);
        File.Delete(RecordPath(root));
    }

    /// <summary>
    /// The process id in the record names a process started when the record says, running this command with this
    /// instance on its command line. The command line can be read where <c>ps</c> exists; on Windows it cannot be read here,
    /// so nothing is ever signalled there on the strength of a record.
    /// </summary>
    internal static bool ProvedToBeTheListener(Record record)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using Process process = Process.GetProcessById(record.ProcessId);
            TimeSpan age = DateTimeOffset.Parse(record.StartedAt, CultureInfo.InvariantCulture) - process.StartTime.ToUniversalTime();
            if (age < TimeSpan.FromSeconds(-1) || age > TimeSpan.FromMinutes(2))
            {
                return false;
            }

            ProcessStartInfo ps = new("ps") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (string argument in new[] { "-p", record.ProcessId.ToString(CultureInfo.InvariantCulture), "-o", "command=" })
            {
                ps.ArgumentList.Add(argument);
            }

            using Process reader = Process.Start(ps)!;
            string command = reader.StandardOutput.ReadToEnd();
            reader.WaitForExit();
            return command.Contains("integration serve", StringComparison.Ordinal) &&
                command.Contains("--instance " + record.Instance, StringComparison.Ordinal) &&
                command.Contains(record.Root, StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void Terminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(10_000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
    }

    private static bool WaitUntil(Func<bool> condition, TimeSpan wait)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > wait)
            {
                return false;
            }

            Thread.Sleep(100);
        }

        return true;
    }
}
