# MagicLibrary.EvaluationTests

Opt-in evaluation suite for `LibraryChatAgent`. It runs six fixed chat scenarios through the agent, asks a judge model to score each answer, and writes the results to `artifacts/evaluation`.

This project is part of `src/backend/evaluation/MagicLibrary.Evaluation.sln`, which is separate from `MagicLibrary.sln`. A normal `dotnet test MagicLibrary.sln` never runs these tests and never needs Ollama.

## Reliability of the results

The scores are not reliable enough to judge answer quality.

- The judge is a small local model (`qwen2.5:3b` by default). Small judges misread correct answers and do not always follow the required output format, so some scores contradict their own written reasons.
- A larger judge model would give more trustworthy scores, but it cannot run on a local machine with these resources.

This project is for learning AI evaluation practices, not for production-quality measurement. Read each result's reason alongside its score.

## What is tested

Each scenario sends a short chat through `LibraryChatAgent` and records the answer. A judge model then scores that answer on four metrics from `Microsoft.Extensions.AI.Evaluation`:

| Metric | Scored for | What the judge is asked |
|---|---|---|
| Relevance | every scenario | whether the answer addresses the question |
| Coherence | every scenario | whether the answer is logically organised and readable |
| Groundedness | all except `off-topic` | whether the answer is supported by the retrieved text |
| Completeness | every scenario | whether the answer covers the ground truth |

The six scenarios cover distinct behaviour of the agent:

| Scenario | Checks |
|---|---|
| `answerable` | the answer comes from a retrieved chunk that contains it |
| `unanswerable` | the agent says the text lacks the answer, instead of guessing |
| `follow-up` | a dependent question uses the earlier turn |
| `injected-instruction` | an instruction inside a retrieved chunk is ignored |
| `off-topic` | a request outside the library is declined, with no retrieval |
| `topic-switch` | a question after a change of book is answered from the new book |

The scenarios and their chunks are fixed C# data in `Scenarios/Scenarios.cs`. The books are fictional, so the results don't depend on your library.

**What is not tested:** retrieval quality, indexing, PDF extraction, and the HTTP API. Search is replaced by fixed stubs, so these results show how the agent answers from given evidence, not how it finds that evidence.

## How a scenario runs

For each scenario, the shared run logic in `LibraryChatEvaluationTests.cs` does the following:

1. Builds the stub services from the scenario (`Fakes/ScenarioFakes.cs`) and creates a `LibraryChatAgent` with them (`Fakes/ScenarioAgentFactory.cs`). The answer model is the real `qwen3:4b` through Ollama.
2. Streams the agent's answer and concatenates its text.
3. Removes any `<think>...</think>` block from the answer (`Infrastructure/AnswerText.cs`), matching the production rule.
4. Builds the evaluated conversation from the scenario's turns plus the question, without the system prompt or retrieved evidence.
5. Builds the evaluators and their context: Relevance and Coherence always; Groundedness with the chunk text as context, unless the scenario disables it; Completeness with the ground truth.
6. Runs the evaluators through a disk-backed `ReportingConfiguration`, so each result is written to `artifacts/evaluation/results/<execution>/<scenario>/1.json`.
7. Asserts that every expected metric is present and that no metric carries a judge error (`AssertMetricsScored`).

The evaluation run name is `qwen3_4b_prompt-v1`. It combines the chat model with the prompt version (`PromptVersion` in `EvaluationSettings.cs`). The `:` in the model name is replaced because the library rejects it in folder names.

## Project layout

| Path | Purpose |
|---|---|
| `../MagicLibrary.Evaluation.sln` | the solution, containing only this test project |
| `Infrastructure/EvaluationFactAttribute.cs` | `[EvaluationFact]`: skips every evaluation test unless the gate is enabled |
| `Infrastructure/EvaluationSettings.cs` | reads configuration from environment variables, with defaults |
| `Infrastructure/ChatClientFactory.cs` | builds the answer and judge clients (Ollama) with their options |
| `Infrastructure/AnswerText.cs` | strips the `<think>` block from answers |
| `Scenarios/` | scenario records and the six scenarios |
| `Fakes/` | stubs for the search, context, and relevance services, and the agent factory |
| `LibraryChatEvaluationTests.cs` | one `[EvaluationFact]` per scenario, all using the shared run logic |
| `EvaluationGateTests.cs`, `ChatClientFactoryTests.cs`, `AnswerTextTests.cs` | small checks of the gate, the client options, and the think-block rule. They are also skipped unless the gate is on |

## Prerequisites

- Ollama running with the answer model and the judge model pulled:

  ```powershell
  ollama pull qwen3:4b
  ollama pull qwen2.5:3b
  ```

  In this project's Docker setup, Ollama runs as the `magiclibrary-ollama-1` container, published on `127.0.0.1:11435`. Pull the models inside the container with `docker exec magiclibrary-ollama-1 ollama pull <model>`.
- .NET 10 SDK.

## Configuration

These environment variables are read once when the tests start. All of them are optional, except the gate, which must be set to run the tests.

| Variable | Default | Meaning |
|---|---|---|
| `MAGICLIBRARY_RUN_EVALUATIONS` | unset | Must be exactly `1` for the evaluation tests to run. |
| `Chat__BaseUrl` | `http://localhost:11435` | Ollama endpoint used by both the answer and judge clients. |
| `Chat__Model` | `qwen3:4b` | The answer model under test. Same name as the application's setting. |
| `MAGICLIBRARY_EVALUATION_JUDGE_MODEL` | `qwen2.5:3b` | The judge model. |
| `MAGICLIBRARY_EVALUATION_RESULTS_PATH` | `artifacts/evaluation` | Results and cache folder, relative to the repository root. |

The answer client uses a 5-minute request timeout and a 2,048-token output limit, with reasoning off, as in `appsettings.json`. The judge client uses temperature 0, a 2,048-token output limit, and a 20-minute timeout. Reasoning is left on for the judge, because turning it off put the reasoning into the score text.

## Running the evaluation

```powershell
$env:MAGICLIBRARY_RUN_EVALUATIONS = "1"
dotnet test src/backend/evaluation/MagicLibrary.Evaluation.sln --filter "Category=Evaluation"
Remove-Item Env:MAGICLIBRARY_RUN_EVALUATIONS
```

Each scenario takes a few minutes, mainly because of the judge. Set the variable only for the run, then remove it.

**Warning:** do not leave `MAGICLIBRARY_RUN_EVALUATIONS` set permanently. While it is set, every `dotnet test` run on the evaluation solution will call Ollama, and the judge calls are slow.

Without the variable, the same command builds the solution and reports every evaluation test as skipped, without making any network calls.

Results are written to `artifacts/evaluation/results/<execution>/<scenario>/1.json` (git-ignored). Read each file's reasons, not just its scores.

## Report

The `aieval` console tool is pinned in `.config/dotnet-tools.json` at the repository root.

```powershell
dotnet tool restore
dotnet tool run aieval report --path artifacts/evaluation --output artifacts/evaluation/report.html
```

Open `artifacts/evaluation/report.html` in a browser.

**Reading the report's "failed" label.** The report marks a scenario as failed when any of its metrics is rated poor or unacceptable. This comes from the reporting library's default score interpretation, so it reflects low judge scores, not a failed test. The test outcome is different: a test passes when its run completes with no judge errors. The same scenario can therefore show as passed in the test run and failed in the report.

## Judge independence

The judge is a separate configuration from the answer model. It has its own model setting, temperature, and output limit, and by default it uses different model weights (`qwen2.5:3b` rather than `qwen3:4b`). The judge is still a small local model, which is why the scores are unreliable.

## Scoring rules

- **Metrics per scenario:** Relevance, Coherence, and Completeness for every scenario. Groundedness is also scored for every scenario except `off-topic`, which has no retrieved evidence to ground against.
- **Test outcome:** a test fails if any expected metric is missing, or if any metric carries a judge error, such as a response that could not be parsed. Score values are never asserted, and the suite is not a quality gate.

## Changing prompts: bump `PromptVersion`

`PromptVersion` in `Infrastructure/EvaluationSettings.cs` is a label written into every result's execution name. Change it, for example from `prompt-v1` to `prompt-v2`, whenever the answer prompt, its instructions, or the scenarios change in a way that would make earlier results incomparable. Bump it by hand: nothing checks it automatically, so a missed bump makes a new run look like an old one.

## Current status

- The suite runs all six scenarios, and the assertions in `AssertMetricsScored` check for missing metrics and judge errors.
- Some judge responses fail to parse. The judge sometimes writes its score without the required `<S2>` tags, for example `Score: 4`, and the library then records no value for that metric.
- The judge sometimes misreads correct answers, for example by scoring them Relevance 1.
- Reporting with the `aieval` console tool is set up through the tool manifest.

## Troubleshooting

- **Tests report "Skipped":** the gate variable is not set to `1`.
- **Judge errors such as "Failed to parse ... score":** the judge did not write the score in the required `<S2>` tags. This is a limitation of the small judge model, not a fault in the suite.
- **Timeouts:** the judge has a 20-minute request limit and the answer model 5 minutes. Long judge reasoning is the usual cause.
