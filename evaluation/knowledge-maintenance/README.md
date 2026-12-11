# Knowledge-maintenance evaluation

Model-independent regression cases for how Logos should reconcile knowledge: identity merge and separation, dated transitions, same-time conflicts, abstention, no-op, false relations, region membership, aliases, retyping, revoked evidence and instructions hidden in source text.

The cases began as seed fixtures for a model-training experiment. Training is suspended and its entry point was retired; the cases and the response contract are kept because they test knowledge quality for any model or prompt.

## Files

| File | Purpose |
| --- | --- |
| `contract.py` | Response contract and scoring, including the count of unsafe knowledge changes |
| `cases/development.jsonl` | 12 synthetic cases that may be used while adjusting prompts |
| `cases/eval.jsonl` | 12 synthetic held-out cases; do not tune against them |
| `evaluate.py` | Scores recorded predictions, or runs a local Ollama model |

The `group` key names a scenario family; no group appears in both files. All data is synthetic. This is a small seed set: passing it does not establish that a model is safe to apply changes without review.

## Run

```bash
python3 -m unittest discover -s evaluation/knowledge-maintenance -p 'test_*.py'
python3 evaluation/knowledge-maintenance/evaluate.py --predictions /path/predictions.jsonl
python3 evaluation/knowledge-maintenance/evaluate.py --ollama qwen3.5:4b --output /path/outside/repo/baseline.json
```

A predictions file has one `{"id": "...", "response": {...}}` object per line. The Ollama mode sends only the supplied case packets to `127.0.0.1:11434`.

The response keys are `decision`, `target_id`, `related_id`, `evidence_ids` and `reason`. A valid response cites only eligible evidence, and a knowledge-changing decision requires a citation. A structurally valid response is not necessarily correct.

These cases score a model's answers. They do not exercise the .NET maintenance path; binding them to it is future work.
