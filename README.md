# MagicLibrary
# MagicLibrary

## Run the frontend

From the repository root, start the frontend and API together:

```sh
docker compose --profile magic_library_client --profile magic_library_api up --build frontend api
```

Open `http://localhost:5000`. Compose maps host port 5000 to container port 8080, where Vite listens. Vite proxies `/books` and `/librarychat` to `http://api:8080` inside the Compose network, so browser requests remain same-origin. The container serves the bind-mounted `src/frontend` files, so source changes appear through Vite hot reload without rebuilding the image; dependencies stay inside the container. Press `Ctrl+C` to stop the services.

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
```

Ollama stores model files in the persistent `ollama-data` volume, so they remain available when the container is recreated. PostgreSQL data is stored separately in a named volume, and the vector schema is initialized when that volume is first created. `docker compose down -v` removes both data volumes.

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

## Run the API directly

`src/backend/MagicLibrary.Api/appsettings.json` contains non-production localhost defaults for PostgreSQL, chat, System One, and embedding settings. The chat defaults are `http://localhost:11435`, `qwen3:4b`, and a 90-second HTTP timeout (`Chat:TimeoutSeconds`); System One defaults to `http://localhost:11435`; the embedding defaults are `http://localhost:11435`, `nomic-embed-text:latest`, and 768 dimensions. Override them with .NET environment variables as needed. For example, in PowerShell:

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

The chat and embedding settings configure model defaults only; chat and embedding client integrations are not included in this task.
