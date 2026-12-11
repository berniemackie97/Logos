using Praxis.Application.Originals;
using Praxis.Application.Sources;
using Praxis.Domain.Intake;
using Praxis.Infrastructure.FileSystem;

namespace Praxis.Infrastructure.Intake;

/// <summary>
/// Owner-approved watched folder. Runs filesystem notifications plus periodic rescans,
/// survives the folder going offline, honors owner pause and signals the processing pipeline
/// after each capture. Scanning, rename correlation and status are separate components.
/// </summary>
public sealed class WatchedFolderIntake
{
    private const string UnverifiableProblem = "This folder's file system cannot prove it was not replaced, so it cannot be approved for intake.";
    private const string OfflineProblem = "The approved Inbox is unavailable. Reconnect it; captured originals remain preserved.";
    private static readonly TimeSpan MinimumScanSpacing = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan WatcherRetryInterval = TimeSpan.FromSeconds(30);

    private readonly string root;
    private readonly TimeSpan rescanInterval;
    private readonly Action<string> report;
    private readonly Action notifyCaptured;
    private readonly IntakeStatusTracker status;
    private readonly ObservedRenameCorrelator renames;
    private readonly WatchedFileReconciler reconciler;
    private readonly SemaphoreSlim scanLock = new(1, 1);
    private readonly SemaphoreSlim? sharedScanLock;
    private readonly SemaphoreSlim wakeSignal = new(0, 1);
    private readonly TimeProvider clock;
    private int wakePending;
    private int watcherFaulted;
    private bool rootWasOffline;
    private int requiresApproval;
    private string? approvedIdentity;
    private readonly Func<string, string?> readIdentity;
    private DateTimeOffset retryWatcherAfter;

    public WatchedFolderIntake(ISourceRepository sources, IOriginalStore originals, string catalogDirectory, string intakeDirectory, TimeSpan? quietPeriod = null, TimeSpan? rescanInterval = null, Action<string>? status = null, Action? onCaptured = null, SemaphoreSlim? sharedScanLock = null, TimeProvider? clock = null, Action<string>? onStateTransition = null, bool requireInitialApproval = false, Func<string, string?>? identityReader = null)
    {
        readIdentity = identityReader ?? DirectoryIdentity.TryRead;
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(originals);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(intakeDirectory);
        if (!Path.IsPathFullyQualified(intakeDirectory))
        {
            throw new ArgumentException("The intake directory must be absolute.", nameof(intakeDirectory));
        }

        TimeSpan quiet = quietPeriod ?? TimeSpan.FromSeconds(3);
        if (quiet < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(quietPeriod));
        }

        this.rescanInterval = rescanInterval ?? TimeSpan.FromSeconds(10);
        if (this.rescanInterval < TimeSpan.FromMilliseconds(100))
        {
            throw new ArgumentOutOfRangeException(nameof(rescanInterval));
        }

        // Watcher events, scans and stored locators must agree on one spelling of the folder.
        root = requireInitialApproval ? Path.GetFullPath(intakeDirectory) : FileSystemPaths.Canonicalize(intakeDirectory);
        this.status = new IntakeStatusTracker(onStateTransition);
        requiresApproval = requireInitialApproval ? 1 : 0;
        if (requireInitialApproval)
        {
            this.status.SetState(Directory.Exists(root) ? "reapproval_required" : "offline",
                Directory.Exists(root) ? "Confirm this folder before resuming intake." : OfflineProblem);
        }
        else
        {
            approvedIdentity = readIdentity(root);
            if (approvedIdentity is null && Directory.Exists(root))
            {
                // The folder exists but its identity cannot be established, so it can never be verified.
                requiresApproval = 1;
                this.status.SetState("reapproval_required", UnverifiableProblem);
            }
        }
        this.sharedScanLock = sharedScanLock;
        report = status ?? (_ => { });
        notifyCaptured = onCaptured ?? (() => { });
        FileSourceIntake intake = new(originals, catalogDirectory);
        this.clock = clock ?? TimeProvider.System;
        renames = new ObservedRenameCorrelator(sources, intake, root, report, Signal, this.clock);
        reconciler = new WatchedFileReconciler(sources, intake, root, quiet, renames, this.status, report);
    }

    public string RootPath => root;

    public IntakeStatus Snapshot() => status.Snapshot();

    public bool IsApprovedAndAvailable =>
        Volatile.Read(ref requiresApproval) == 0 && Directory.Exists(root) &&
        (File.GetAttributes(root) & FileAttributes.ReparsePoint) == 0 &&
        Volatile.Read(ref approvedIdentity) is { } approved && approved == readIdentity(root);

    public IntakeStatus ApproveRoot(string selectedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selectedPath);
        if (!Path.IsPathFullyQualified(selectedPath) || !Directory.Exists(selectedPath) ||
            (File.GetAttributes(selectedPath) & FileAttributes.ReparsePoint) != 0 ||
            FileSystemPaths.Canonicalize(selectedPath) != root)
        {
            throw new ArgumentException("Reapproval requires selecting the same existing, non-linked folder.", nameof(selectedPath));
        }

        // Approval records what the folder is; if that cannot be established there is nothing to approve.
        string identity = readIdentity(root) ?? throw new InvalidOperationException(UnverifiableProblem);
        Volatile.Write(ref approvedIdentity, identity);
        Interlocked.Exchange(ref requiresApproval, 0);
        renames.Clear();
        reconciler.InvalidateAll();
        status.SetState("resuming");
        Signal();
        return status.Snapshot();
    }

    public IntakeStatus SetPaused(bool pause)
    {
        bool resuming = status.IsPaused && !pause;
        status.SetPaused(pause);
        if (resuming)
        {
            reconciler.InvalidateAll();
        }

        Signal();
        return status.Snapshot();
    }

    public IntakeStatus RequestRescan()
    {
        Signal();
        return status.Snapshot();
    }

    /// <summary>Runs one reconciliation pass; returns the number of new revisions captured.</summary>
    public async Task<int> ReconcileAsync(DateTimeOffset now, CancellationToken cancellationToken = default) =>
        (await ReconcileCoreAsync(now, notificationsUnavailable: false, cancellationToken)).Imported;

    private async Task<WatchedScanResult> ReconcileCoreAsync(DateTimeOffset now, bool notificationsUnavailable, CancellationToken cancellationToken)
    {
        await scanLock.WaitAsync(cancellationToken);
        bool sharedHeld = false;
        try
        {
            if (status.IsPaused || Volatile.Read(ref requiresApproval) != 0)
            {
                return new WatchedScanResult(0, 0, null);
            }

            if (!IsApprovedAndAvailable)
            {
                bool offline = !Directory.Exists(root);
                Interlocked.Exchange(ref requiresApproval, 1);
                status.SetState(offline ? "offline" : "reapproval_required",
                    offline ? OfflineProblem : "The watched folder identity changed; reapproval is required.");
                return new WatchedScanResult(0, 0, null);
            }

            if (sharedScanLock is not null)
            {
                await sharedScanLock.WaitAsync(cancellationToken);
                sharedHeld = true;
            }

            status.SetState("scanning");
            WatchedScanResult result = await reconciler.ReconcileAsync(now, cancellationToken);
            if (result.Imported != 0)
            {
                notifyCaptured();
            }

            status.RecordSuccessfulScan(now, result.ObservedFiles, result.Imported, notificationsUnavailable, result.SkippedLinks);
            return result;
        }
        finally
        {
            if (sharedHeld)
            {
                sharedScanLock!.Release();
            }

            scanLock.Release();
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        FileSystemWatcher? watcher = null;
        DateTimeOffset lastScanStarted = DateTimeOffset.MinValue;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TimeSpan delay = rescanInterval;
                if (status.IsPaused)
                {
                    watcher?.Dispose();
                    watcher = null;
                    renames.Clear();
                    status.SetState("paused", "New file capture is paused by the owner.");
                }
                else
                {
                    TimeSpan sincePrevious = clock.GetUtcNow() - lastScanStarted;
                    if (sincePrevious < MinimumScanSpacing)
                    {
                        await Task.Delay(MinimumScanSpacing - sincePrevious, cancellationToken);
                    }

                    lastScanStarted = clock.GetUtcNow();
                    watcher = MaintainWatcher(watcher);
                    WatchedScanResult? scan = await TryScanAsync(watcher is null, cancellationToken);
                    if (scan is { NextScanDelay: { } due })
                    {
                        delay = due < rescanInterval ? due : rescanInterval;
                    }

                }

                await wakeSignal.WaitAsync(delay, cancellationToken);
                Interlocked.Exchange(ref wakePending, 0);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            watcher?.Dispose();
            status.SetState("stopped");
        }
    }

    internal void QueueRename(string previousPath, string currentPath)
    {
        reconciler.Invalidate(previousPath);
        reconciler.Invalidate(currentPath);
        renames.Queue(previousPath, currentPath);
    }

    internal void QueueChanged(string path)
    {
        reconciler.Invalidate(path);
        Signal();
    }

    internal void NotifyWatcherError()
    {
        Interlocked.Exchange(ref watcherFaulted, 1);
        reconciler.InvalidateAll();
        Signal();
    }

    /// <summary>
    /// Keeps a notification watcher matched to the folder's availability: dropped while the
    /// folder is offline, recreated after a watcher error. Rescans continue either way.
    /// </summary>
    private FileSystemWatcher? MaintainWatcher(FileSystemWatcher? watcher)
    {
        if (!Directory.Exists(root))
        {
            status.SetState("offline", OfflineProblem);
            if (!rootWasOffline)
            {
                rootWasOffline = true;
                Interlocked.Exchange(ref requiresApproval, 1);
                renames.Clear();
                reconciler.InvalidateAll();
                report("Watched directory is offline; captured originals are retained.");
            }

            watcher?.Dispose();
            return null;
        }

        if (rootWasOffline)
        {
            rootWasOffline = false;
            reconciler.InvalidateAll();
        }

        string? approved = Volatile.Read(ref approvedIdentity);
        if (approved is null || approved != readIdentity(root))
        {
            Interlocked.Exchange(ref requiresApproval, 1);
        }

        if (Volatile.Read(ref requiresApproval) != 0)
        {
            watcher?.Dispose();
            status.SetState("reapproval_required", "The watched folder was unavailable or replaced; confirm its identity before resuming intake.");
            return null;
        }

        if (watcher is not null && Interlocked.Exchange(ref watcherFaulted, 0) == 0)
        {
            return watcher;
        }

        if (watcher is not null)
        {
            watcher.Dispose();
            renames.Clear();
            reconciler.InvalidateAll();
            retryWatcherAfter = clock.GetUtcNow() + WatcherRetryInterval;
        }

        if (clock.GetUtcNow() < retryWatcherAfter)
        {
            return null;
        }

        try
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("The watched directory cannot be linked.");
            }

            Interlocked.Exchange(ref watcherFaulted, 0);
            FileSystemWatcher created = CreateWatcher();
            status.SetState("resuming");
            report("Watching the approved directory.");
            return created;
        }
        catch (IOException)
        {
            status.SetState("degraded", "Filesystem notifications are unavailable; polling and retrying.");
            report("Watcher setup will retry.");
        }
        catch (UnauthorizedAccessException)
        {
            status.SetState("degraded", "Watcher access denied.");
            report("Watcher setup denied.");
        }
        catch (InvalidDataException)
        {
            status.SetState("degraded", "Watcher configuration rejected.");
            report("Watcher setup rejected.");
        }

        retryWatcherAfter = clock.GetUtcNow() + WatcherRetryInterval;
        return null;
    }

    private async Task<WatchedScanResult?> TryScanAsync(bool notificationsUnavailable, CancellationToken cancellationToken)
    {
        try
        {
            return await ReconcileCoreAsync(clock.GetUtcNow(), notificationsUnavailable, cancellationToken);
        }
        catch (IOException)
        {
            bool offline = !Directory.Exists(root);
            if (offline)
            {
                Interlocked.Exchange(ref requiresApproval, 1);
                renames.Clear();
                reconciler.InvalidateAll();
            }

            status.SetState(offline ? "offline" : "degraded", offline ? OfflineProblem : "Intake scan will retry.");
            report("Intake scan will retry.");
        }
        catch (UnauthorizedAccessException)
        {
            status.SetState("degraded", "Intake scan access denied.");
            report("Intake scan denied.");
        }
        catch (InvalidDataException exception)
        {
            status.SetState("degraded", "Intake scan rejected input: " + exception.Message);
            report("Intake scan rejected input.");
        }

        return null;
    }

    private FileSystemWatcher CreateWatcher()
    {
        FileSystemWatcher watcher = new(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime
        };
        watcher.Created += (_, change) => QueueChanged(change.FullPath);
        watcher.Changed += (_, change) => QueueChanged(change.FullPath);
        watcher.Deleted += (_, change) => QueueChanged(change.FullPath);
        watcher.Renamed += (_, change) => QueueRename(change.OldFullPath, change.FullPath);
        watcher.Error += (_, _) => NotifyWatcherError();
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void Signal()
    {
        if (Interlocked.CompareExchange(ref wakePending, 1, 0) == 0)
        {
            wakeSignal.Release();
        }
    }
}
