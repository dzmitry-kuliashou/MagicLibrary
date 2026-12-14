# MagicLibrary

MagicLibrary is a local, single-user PDF library with a web interface for browsing books, indexing them, and asking questions grounded in their contents. PDF files are read from a configured local directory; the application extracts page text and creates searchable chunks. Local AI models are used to:

- Extract keywords from indexed books and search terms from chat questions.
- Decide when library evidence is needed and which conversation context is relevant.
- Generate embeddings to retrieve relevant passages from the library.
- Generate and stream grounded answers with application-managed source references.

## What the application does

The backend can scan the configured library directory for PDFs, register new books, and index or reindex an individual book. Indexing extracts PDF metadata and page text, chunks the text, generates embeddings and keywords, and stores the results with book and page references. Jobs run in the API process and expose their progress and errors. The API also supports paginated book listing, book details and metadata updates, book lookup by title/author/keywords, and semantic retrieval of relevant chunks for chat.

Library-wide and book-scoped conversations are persisted and can be resumed. Chat uses retrieved passages and conversation history to generate grounded answers with a local model. Responses stream over Server-Sent Events, including separate thinking and answer text events; source references are retained with assistant messages and returned by the conversation API.

The frontend currently provides:

- A paginated book table with indexing status and an action to index new books.
- A book details page for editing title and author, viewing book conversations, chatting about that book, and reindexing it.
- Library-wide chat and conversation history, with streamed thinking and Markdown-formatted answers.
- Selecting a historical conversation loads it into the matching library or book chat, where the conversation can be continued.
- Loading, progress, empty, and error states for the main workflows.

The frontend does not currently have a separate semantic-search screen, PDF upload/deletion, or a source-reference display in chat. Books are supplied through the mounted library directory.

## Technologies

**Backend:** C# and .NET 10 / ASP.NET Core Web API, organized as a Domain-Driven Design (DDD-lite) modular monolith with Core, Application, Infrastructure, Contract, and API projects. Core contains domain concepts and rules; Application orchestrates use cases; Infrastructure implements persistence, PDF, and AI integrations; API exposes HTTP endpoints and streaming. MediatR and FluentValidation support application workflows. PostgreSQL 17 stores data, with Marten for document persistence and pgvector for chunk embeddings. PdfPig extracts PDF text. Ollama provides local model inference; chat and embeddings use OllamaSharp and Microsoft.Extensions.AI, while the System One classifier uses its configured HTTP endpoint.

**Frontend:** React 19 and TypeScript with Vite, React Router for the two screens, TanStack Query for server state, Mantine for UI components, and React Markdown for assistant answers.

**Local services and tests:** Docker Compose runs the API, PostgreSQL/pgvector, Ollama, and optionally the Vite client. Backend tests use xUnit; database integration tests use PostgreSQL Testcontainers. The frontend build runs TypeScript project checks and Vite.

## Chat orchestration

`LibraryChatAgent` coordinates several model-backed stages rather than delegating to autonomous agents:

1. The System One model (`tev1:4b` by default) evaluates whether the latest user message needs book evidence.
2. For library-wide chat, the chat model (`qwen3:4b` by default) extracts title, author, and keyword terms to identify candidate books.
3. For every request that needs book retrieval, System One selects retrieval context from the latest user message, up to two earlier user messages, and the latest assistant response when it adds useful search context. The embedding model (`nomic-embed-text:latest` by default) embeds the selected retrieval query. This selection is only for retrieval; the answer model still receives the full conversation history.
4. pgvector retrieves relevant chunks, scoped to the current book when chatting from a book page, and the chat model generates the streamed answer using the full conversation history and retrieved evidence. Source references are saved with the assistant message.

The System One model is configured separately under `SystemOne:Model`; it is not the embedding model or the answer-generation model.

## Run the frontend

From the repository root, start the frontend and API together:

```sh
docker compose --profile magic_library_client --profile magic_library_api up --build frontend api
```

Open `http://localhost:5000`. Compose maps host port 5000 to container port 8080, where Vite listens. Vite proxies `/books`, `/conversations`, `/indexing-jobs`, and `/librarychat` to `http://api:8080` inside the Compose network, so browser requests remain same-origin. The container serves the bind-mounted `src/frontend` files, so source changes appear through Vite hot reload without rebuilding the image; dependencies stay inside the container. Press `Ctrl+C` to stop the services.

To run Vite on the host instead, start the API with the command in [Run the API and PostgreSQL with Docker Compose](#run-the-api-and-postgresql-with-docker-compose), then run `npm run dev` from `src/frontend`. The proxy defaults to `http://localhost:5100`; set `VITE_API_BASE_URL` before starting Vite to use a different backend target.

## Run the API and PostgreSQL with Docker Compose

From the repository root, start the API and pgvector database with:

```sh
docker compose --profile magic_library_api up --build -d
```

Compose waits for PostgreSQL's health check before starting the API. The API listens on `http://localhost:5100`. The Compose stack includes one Ollama service shared by chat, System One classification, and embeddings. The API reaches it at `http://ollama:11434`; local tools and direct API runs can reach it at `http://localhost:11435`.

Pull the models explicitly after the services start:

```sh
docker compose exec ollama ollama pull qwen3:4b
docker compose exec ollama ollama pull nomic-embed-text:latest
docker compose exec ollama ollama pull tev1:4b
```

Ollama stores model files in the persistent `ollama-data` volume, so they remain available when the container is recreated. The third model is the default System One model configured in `appsettings.json`. PostgreSQL data is stored separately in a named volume, and the vector schema is initialized when that volume is first created. `docker compose down -v` removes both data volumes.

The Compose stack accepts these optional environment variables:

| Variable | Default | Purpose |
|---|---|---|
| `POSTGRES_PASSWORD` | `magiclibrary-local` | Local PostgreSQL password; use a different value for local environments that need it. |
| `CHAT_MODEL` | `qwen3:4b` | Chat model served by Ollama. Set this before starting Compose to choose another model, and pull that model into the Ollama volume explicitly. |
| `EMBEDDING_PROVIDER` | `Ollama` | Selected embedding provider name. |
| `EMBEDDING_MODEL` | `nomic-embed-text:latest` | Selected embedding model. |
| `EMBEDDING_DIMENSIONS` | `768` | The model's output dimension; must be between 1 and 2000 for the HNSW vector index. |

For example, in PowerShell, select another chat model before starting the stack, then pull it:

```powershell
$env:CHAT_MODEL = "qwen3:8b"
docker compose up --build -d
docker compose exec ollama ollama pull qwen3:8b
```

The chat model can be changed independently of the embedding model; both use the same Ollama service, and changing the chat model does not affect the embedding settings. Use one embedding model per database, and ensure its output dimension matches `EMBEDDING_DIMENSIONS`. Changing dimensions requires recreating the database schema and re-embedding stored chunks. PostgreSQL initialization scripts run only for a fresh data volume.

Keyword extraction requests structured JSON, disables model thinking, limits each response to `KeywordExtraction:MaxGeneratedTokens` tokens (128 by default), and times out after 60 seconds. A timeout is recorded as a per-book indexing error so the background job can finish instead of remaining in the running state.

## Run the observability stack

Start the telemetry services independently of the API, database, and Ollama:

```sh
docker compose --profile observability up -d otel-collector prometheus loki tempo grafana
```

Open the provisioned dashboard at `http://localhost:3000`. Its cumulative token panel aggregates input and output tokens by component since the current API process started.

To stop the observability services without removing their containers or named data volumes:

```sh
docker compose --profile observability stop otel-collector prometheus loki tempo grafana
```

The host API defaults to the local Collector's OTLP gRPC endpoint, `http://localhost:4317`. The Compose API service uses `http://otel-collector:4317` on the Compose network. Start the observability profile before the API to receive telemetry. If the Collector is unavailable, application work continues; set `Telemetry__Otlp__Enabled=false` to disable exporting.

```powershell
dotnet run --project src/backend/MagicLibrary.Api/MagicLibrary.Api.csproj
```

Set `OTEL_EXPORTER_OTLP_ENDPOINT` to override the endpoint for a host run. Set `Telemetry__Otlp__Enabled=false` to disable export even when an endpoint is configured. The exporter follows the standard OpenTelemetry `OTEL_*` settings, so `OTEL_EXPORTER_OTLP_PROTOCOL` selects gRPC or HTTP/protobuf.

### Telemetry coverage and data

The API exports traces, metrics, and logs for AI chat and PDF indexing. Each chat request sets its outcome on the ASP.NET Core server span, and each AI stage is a span under it. Each model call made through the Microsoft.Extensions.AI client is a child span of its stage. Logs are written only where a failure is handled: conversation generation or completion failures, indexing worker failures, and page-indexing stage warnings. Each failure is logged once, with its exception.

The main metrics are:

- `magiclibrary.ai.request.duration` (seconds): one measurement per chat request. Its `_count` series gives request totals and success or failure by `magiclibrary.outcome`. Outcomes are `completed`, `failed`, `cancelled` and `incomplete` (no terminal event was seen).
- `magiclibrary.ai.stage.duration` (seconds): one measurement per AI stage, with `magiclibrary.operation`, `magiclibrary.component`, `magiclibrary.stage` and `magiclibrary.outcome`.
- `magiclibrary.ai.books.retrieved`: distinct books represented in semantic-search results, not the number of returned chunks.
- `magiclibrary.ai.tokens`: provider-reported input and output tokens by `magiclibrary.operation`, `magiclibrary.component` and `gen_ai.token.type`.
- `gen_ai.client.token.usage` and `gen_ai.client.operation.duration`: emitted by the Microsoft.Extensions.AI middleware for each wrapped chat or embedding call. Tokens carry `gen_ai.token.type` and `gen_ai.request.model`.

Attributes use fixed categories only. `error.type` is the full exception type name and appears only on failed outcomes. The exception event records the type and stack trace, not the exception message.

There are two token views, and they cover different calls. `magiclibrary.ai.tokens` covers every AI stage, including the System One classifiers that call Ollama directly over HTTP, so use it for per-component totals. `gen_ai.client.token.usage` covers only calls made through the wrapped clients, so use it for per-model totals.

Token metrics are recorded only when the provider supplies valid usage counts. Missing counts are omitted, never estimated. AI telemetry does not record prompts, generated answers, or document text, and the middleware runs with sensitive content capture disabled. Metric labels never contain user, request, book, or document identifiers.

The API exports metrics with delta temporality every 15 seconds, and the Collector's `delta_to_cumulative` processor converts them to cumulative series for Prometheus. Each new series therefore gets a start time close to its first measurement. Prometheus scrapes with the `created-timestamp-zero-ingestion` feature, which adds a zero sample at that start time, so `rate()` and `increase()` also count the observation that created the series. A series idle for 4 minutes is dropped and starts again from zero.

In Prometheus the names are derived from the OpenTelemetry names: dots become underscores, a `s` unit becomes `_seconds`, and counters gain `_total` (for example `magiclibrary_ai_tokens_total`). These names have not been checked against a running stack.

For an API running in Compose, start the observability stack, then run the API with its configured Collector endpoint:

```sh
docker compose --profile magic_library_api run --rm --service-ports api
```

The stack persists data in named Docker volumes and configures no explicit retention limit; stored telemetry can grow over time.

## Run the API directly

`src/backend/MagicLibrary.Api/appsettings.json` contains non-production localhost defaults for PostgreSQL, chat, System One, and embedding settings. The chat defaults are `http://localhost:11435`, `qwen3:4b`, and a 120-second HTTP timeout (`Chat:TimeoutSeconds`); System One defaults to `http://localhost:11435`; the embedding defaults are `http://localhost:11435`, `nomic-embed-text:latest`, and 768 dimensions. Override them with .NET environment variables as needed. For example, in PowerShell:

Direct API runs and the local launch profile use `http://localhost:5100` by default. Stop the Compose API service before starting the API from the IDE on the same port.

For direct API runs, PostgreSQL must already be running with the `vector` and `pg_trgm` extensions installed. The Compose PostgreSQL initialization script installs these extensions when creating a fresh data volume.

```powershell
$env:ConnectionStrings__MagicLibrary = "Host=localhost;Port=5432;Database=magiclibrary;Username=magiclibrary;Password=your-local-password"
$env:Embedding__Provider = "Ollama"
$env:Chat__BaseUrl = "http://localhost:11435"
$env:Chat__Model = "qwen3:4b"
$env:Chat__TimeoutSeconds = "90"
$env:SystemOne__BaseUrl = "http://localhost:11435"
$env:Embedding__BaseUrl = "http://localhost:11435"
$env:Embedding__Model = "nomic-embed-text:latest"
$env:Embedding__Dimensions = "768"
dotnet run --project src/backend/MagicLibrary.Api/MagicLibrary.Api.csproj
```

The API uses the configured Ollama endpoints for chat, embeddings, and System One classification. Model names and embedding dimensions must match models available in the Ollama instance; pull the models into Ollama before using indexing or chat.

## Evaluation

`src/backend/evaluation/MagicLibrary.Evaluation.sln` is a separate solution that measures answer quality for six fixed chat scenarios with `Microsoft.Extensions.AI.Evaluation`. It is not part of `MagicLibrary.sln`, and its tests are skipped unless `MAGICLIBRARY_RUN_EVALUATIONS=1` is set:

```powershell
$env:MAGICLIBRARY_RUN_EVALUATIONS = "1"
dotnet test src/backend/evaluation/MagicLibrary.Evaluation.sln --filter "Category=Evaluation"
```

Results and judge diagnostics are written under `artifacts/evaluation`, which is git-ignored.

The scores are not reliable enough to judge answer quality. The judge is a small local model (`qwen2.5:3b` by default), and small judges misread correct answers and do not always follow the required output format, so some scores contradict their own written reasons. A larger judge model would be more trustworthy, but it cannot run on a local machine with these resources. This project is for learning AI evaluation practices rather than production-quality measurement, so read each result's reason alongside its score.
