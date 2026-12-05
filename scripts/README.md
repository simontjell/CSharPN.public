# CSharPN Build & Deployment Scripts

Denne folder indeholder scripts til at bygge og deploye CSharPN projektet.

## `serve.sh`

Starter Blazor Server-visualizeren (`CSharPN.Visualizer.Server`) til lokal udvikling.

```bash
./scripts/serve.sh [--port <port>] [--line <n>] [<model.cs>]
```

- `--port <port>` – Port (default: `5000`)
- `<model.cs>` – Vis kun denne model og genindlæs den, når filen gemmes. Ligger filen i et
  projekt, bygges projektet med `dotnet build`; ellers kompileres filen direkte.
- `--line <n>` – Cursorlinje i `model.cs`; i en fil med flere modeller vises den model,
  hvis klasse omslutter linjen.
- `--help` – Vis hjælp

Uden modelfil vises de indbyggede eksempler med en dropdown.

```bash
./scripts/serve.sh
./scripts/serve.sh examples/ClassicExamples/Simple.cs
```

## `build-and-serve-wasm.sh` (Linux/macOS)

Bygger og hoster Blazor WebAssembly-appen lokalt.

### Brug

```bash
./scripts/build-and-serve-wasm.sh [options]
```

### Optioner

- `--host <host>` – Server vært (default: `localhost`)
- `--port <port>` – Server port (default: `8080`)
- `--no-build` – Spring build over, kun host eksisterende build
- `--no-open` – Åbn ikke browser automatisk
- `--help` – Vis hjælp

### Eksempler

```bash
# Build og start server på localhost:8080
./scripts/build-and-serve-wasm.sh

# Start allerede bygget version på port 3000
./scripts/build-and-serve-wasm.sh --port 3000 --no-build

# Build men åbn ikke browser
./scripts/build-and-serve-wasm.sh --no-open

# Host på alle interfaces (f.eks. fra dev container)
./scripts/build-and-serve-wasm.sh --host 0.0.0.0
```

## `build-and-serve-wasm.bat` (Windows)

Samme funktionalitet som bash-versionen, men til Windows.

### Brug

```cmd
build-and-serve-wasm.bat [options]
```

### Eksempler

```cmd
REM Build og start server
build-and-serve-wasm.bat

REM Start uden build på port 3000
build-and-serve-wasm.bat --port 3000 --no-build
```

## `pr-guid.sh`

Bruges af preview-workflows (`deploy-preview.yml`, `cleanup-preview.yml`): beregner en
deterministisk, men uforudsigelig mappe-id for et PR-nummer ud fra `PREVIEW_SEED`.

```bash
PREVIEW_SEED=<hex> ./scripts/pr-guid.sh <pr-nummer>
```

## `create-deploy-key.sh`

Opretter SSH-nøgleparret, som workflows bruger til at skrive til Pages-repoet. Nøglen
skrives til `~/.ssh/pages_deploy_key` (eller den angivne sti), aldrig ind i repoet.

```bash
./scripts/create-deploy-key.sh [<sti-til-nøglefil>]
```

## Typisk workflow

```bash
# 1. Build og start development server
./scripts/build-and-serve-wasm.sh

# 2. (Eller hvis du bare vil hoste eksisterende build)
./scripts/build-and-serve-wasm.sh --no-build
```

## Hvorfor ikke en enkelt HTML-fil?

Blazor WebAssembly kan ikke pakkes i én `file://`-kompatibel HTML.
Årsagen er at Blazor's `dotnet.js` beregner URLs til sine peer-moduler
(`dotnet.runtime.js`, `dotnet.native.js`) dynamisk via `import.meta.url`
→ `locateFile()` → `new URL(filename, scriptDirectory)`.
Det resulterer altid i `file://`-URLs, som Chrome blokerer med CORS-fejl
når de importeres fra en `blob:null`-kontekst.
HTTP-serveren i scriptene omgår dette fuldstændigt.
