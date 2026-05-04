<div align="center">

<h1 align="center" style="margin-bottom:0;">HomeCommand</h1>
<p align="center" style="margin-top:0;"><small><em>kirk</em></small></p>


**A Windows command agent + controller UI.**

HomeCommand is a test project for managing one of your own Windows machines through an agent that phones home to a controller. It is mostly about learning how polling agents, command queues, authenticated requests, file transfer, and controller UIs fit together. 

Now, I have no idea if this will be useful to anyone else, but it was fun to build and I learned some stuff, so here we are. But I guess it isn't practical in any sense so.

<p>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white">
  <img alt="React" src="https://img.shields.io/badge/React-Vite-61DAFB?style=for-the-badge&logo=react&logoColor=111827">
  <img alt="Tailwind" src="https://img.shields.io/badge/Tailwind-CSS-38BDF8?style=for-the-badge&logo=tailwindcss&logoColor=white">
  <img alt="Windows" src="https://img.shields.io/badge/Windows-Agent-0078D4?style=for-the-badge&logo=windows&logoColor=white">
  <img alt="Transport" src="https://img.shields.io/badge/Transport-HTTPS%20Polling-22C55E?style=for-the-badge">
</p>

</div>

---

## What This Is

HomeCommand is a small two-part agent/controller lab project for machines you own or have permission to manage.

The practical purpose is this: manage a Windows box without opening inbound ports, installing OpenSSH Server, or messing with RDP. The agent phones home, then the controller queues built-in tasks, and the web UI serves as the interface (duh).

It also doubles as practice for understanding how C2-style agent/controller architecture works, just in a controlled personal-lab way. To be clear, this is still a test project. The web UI for the most part was vibecoded (Although I had to take over since the UI design AI was pushing out was abysmal to say the least.), the naming is historical, and some of the frontend structure is messy. I guess the important part is that the workflow works.

| Piece | Runs On | Purpose |
| --- | --- | --- |
| `HomeAgent` | Windows target machine | Polls the controller and runs built-in commands. |
| `LaptopController` | Your controller machine | Hosts the API, CLI, and React web UI. |
| `ClientApp` | Built into controller `wwwroot` | React + Vite + Tailwind frontend. |
| `Shared` | Both apps | Which means the protocol models, auth helpers, parsing, logging. |

> Use this responsibly. This is for your own lab/devices, not random machines. You probably already know this, but README files are legally required to say the boring part soooo.

---

## Requirements

| Tool | Why |
| --- | --- |
| Windows | (Yes) This is what the agent is designed for. |
| .NET SDK 10 | Builds the agent, controller, and tests. |
| Node.js + npm | Only needed when rebuilding the web UI. |
| ngrok or similar | Optional, only if the agent needs to reach your controller over the internet. |

Check versions:

```powershell
dotnet --version
node --version
npm --version
```

---

## Local `.env`

The root folder has an `.env.example` template for values that change between setups. Copy it to `.env`, then edit the placeholders:

```powershell
Copy-Item .\.env.example .\.env
notepad .\.env
```

Example root `.env`:

```text
HOMECOMMAND_NGROK_DOMAIN=your-static-ngrok-domain.ngrok-free.dev
HOMECOMMAND_CONTROLLER_URL=https://your-static-ngrok-domain.ngrok-free.dev
HOMECOMMAND_WEB_URL=http://127.0.0.1:6767
HOMECOMMAND_AGENT_LISTEN_URL=http://127.0.0.1:8787
HOMECOMMAND_AGENT_PORT=8787
HOMECOMMAND_POLL_SECONDS=3
```

The apps do not automatically parse `.env` right now. It is mainly a local source of truth for copy/paste commands and build settings. Keep secrets like `sharedSecret` in `pairing.txt` / `controllersettings.json`, not in `.env`.

From the repo root, load `.env` into the current PowerShell session:

```powershell
Get-Content .\.env | Where-Object { $_ -match '^\s*[^#=]+=' } | ForEach-Object {
  $name, $value = $_ -split '=', 2
  [Environment]::SetEnvironmentVariable($name.Trim(), $value.Trim().Trim('"'), 'Process')
}
```

---

## Quick Start

<table>
<tr>
<td width="50%">

### 1. Build The Repo

```powershell
dotnet build .\HomeCommandAgent.sln
dotnet test .\HomeCommandAgent.sln
```

The tests are small, but still run them. Future-you deserves at least that much.

</td>
<td width="50%">

### 2. Build The Web UI

```powershell
cd .\src\LaptopController\ClientApp
npm install
npm run build
cd ..\..\..
```

This writes the frontend bundle to:

```text
src/LaptopController/wwwroot
```

</td>
</tr>
<tr>
<td width="50%">

### 3. Publish The Agent

```powershell
dotnet publish .\src\HomeAgent\HomeAgent.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

Output:

```text
src/HomeAgent/bin/Release/net10.0-windows/win-x64/publish/
```

</td>
<td width="50%">

### 4. Publish The Controller

```powershell
dotnet publish .\src\LaptopController\LaptopController.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true
```

Output:

```text
src/LaptopController/bin/Release/net10.0/win-x64/publish/
```

</td>
</tr>
</table>

Self-contained .NET publish makes large EXEs because the runtime is bundled. If you see around 100 MB, that's why 🥲.

For smaller framework-dependent builds:

```powershell
dotnet publish .\src\HomeAgent\HomeAgent.csproj -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true
dotnet publish .\src\LaptopController\LaptopController.csproj -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true
```

Tradeoff: the machine running the EXE needs the right .NET runtime installed.

---

## First Run And Pairing

<table>
<tr>
<td width="50%">

### Start The Controller

```powershell
.\LaptopController.exe
```

Default URLs:

```text
http://127.0.0.1:6767   web UI
http://127.0.0.1:8787   agent polling API
```

Open:

```text
http://127.0.0.1:6767
```

The controller creates:

```text
controllersettings.json
logs/
```

</td>
<td width="50%">

### Start The Agent

```powershell
.\HomeAgent.exe
```

The agent creates:

```text
%LOCALAPPDATA%\HomeCommandAgent\agentsettings.json
%LOCALAPPDATA%\HomeCommandAgent\pairing.txt
%LOCALAPPDATA%\HomeCommandAgent\logs\
```

Open `pairing.txt`, then pair it in the controller CLI:

```text
pair <agentId> <sharedSecret>
```

</td>
</tr>
</table>

Once paired, the agent appears in the web UI after its next poll.

---

## Using A Tunnel

If the agent is outside your local network, expose the controller polling port:

From the repo root, load `.env` into the current PowerShell session first. Then start ngrok using the values from that file:

```powershell
ngrok http --url=$env:HOMECOMMAND_NGROK_DOMAIN $env:HOMECOMMAND_AGENT_PORT
```

Then point the agent at the ngrok HTTPS URL.

Build-time defaults live here:

```text
src/HomeAgent/AgentBuildConfig.cs
```

`AgentBuildConfig.cs` reads these root `.env` values when they are loaded into the shell before publishing or first run:

```text
HOMECOMMAND_CONTROLLER_URL=https://your-static-ngrok-domain.ngrok-free.dev
HOMECOMMAND_POLL_SECONDS=3
```

Already-initialized agent settings live here:

```text
%LOCALAPPDATA%\HomeCommandAgent\agentsettings.json
```

Restart the agent after changing its controller URL. It will not read your mind. Yet.

---

## Web UI Notes

The React UI is a controller surface for the same queue/result system. It can:

| Area | What it does |
| --- | --- |
| Sessions | Shows paired agents and recent UI activity. |
| Console | Queues built-in commands and shows command results. |
| Files | Browses allowed folders, uploads, downloads, previews/tails files. |
| Processes | Lists processes and kills by PID. |
| Clipboard | Reads or sets remote clipboard text. |
| Transfers | Queues remote URL downloads and shows transfer results. |

Frontend files that matter most:

```text
src/LaptopController/ClientApp/src/App.tsx
src/LaptopController/ClientApp/src/index.css
```

After UI edits:

```powershell
cd .\src\LaptopController\ClientApp
npm run build
```
---

## Controller CLI Commands

| Command | What it does |
| --- | --- |
| `help` | Prints controller + remote command help. |
| `agents` | Lists paired agents. |
| `pair <agentId> <sharedSecret>` | Adds/selects an agent from `pairing.txt`. |
| `agent <agentId>` | Selects the active agent. |
| `queue <agentId> <remote-command>` | Queues a raw remote command for a specific agent. |
| `upload <local-path> <remote-path> [--overwrite]` | Uploads from controller machine to agent machine. |
| `download <remote-path> <local-path>` | Downloads from agent machine to controller machine. |

If only one agent is paired, you can type remote commands directly in the controller CLI.

`help` in the web console is handled locally by the controller too, so it works even when the deployed agent binary is older.

---

## Remote Command Reference

### Navigation And Status

| Command | Description |
| --- | --- |
| `ping` | Health check. |
| `whoami` | Shows the Windows user running the agent. |
| `pwd` | Shows the agent working directory. |
| `cd <path>` | Changes the agent working directory. |
| `agent-status` | Shows agent ID, host, user, controller URL, roots, and working directory. |
| `drives` | Lists Windows drives. |
| `exit-agent` | Stops the agent process. |

### Files

| Command | Description |
| --- | --- |
| `ls <path>` | Lists directory contents. |
| `stat <path>` | Shows file or directory metadata. |
| `read <path> [--tail <bytes>]` | Reads a small text file or tails a larger one. |
| `mkdir <path>` | Creates a directory. |
| `copy-file <src> <dst> [--overwrite]` | Copies a file on the agent machine. |
| `rename <path> <new-name-or-path>` | Renames or moves inside allowed roots. |
| `delete <path> [--recursive] [--force]` | Deletes a file or directory. |
| `download-url <url> --to <path> [--overwrite] [--sha256 <hash>]` | Makes the agent download an HTTP(S) URL directly. |

### Processes

| Command | Description |
| --- | --- |
| `run <path> [--args <args>] [--cwd <path>] [--wait] [--timeout <seconds>]` | Starts an executable from allowed roots. |
| `ps [--include <text>] [--exclude <text>]` | Lists processes with optional filtering. |
| `kill-process --pid <pid>` | Kills a process by PID. |
| `kill-process --name <name> [--force] [--tree]` | Kills matching process names. |

### Shell

| Command | Description |
| --- | --- |
| `powershell <powershell-command>` | Runs a PowerShell command and returns output. |
| `cmd <cmd-command>` | Runs a cmd.exe command and returns output. |

Shell commands are capped at 180 seconds.

### Clipboard

| Command | Description |
| --- | --- |
| `clipboard-get` | Reads remote clipboard text. |
| `clipboard-set <text>` | Sets remote clipboard text. |

---

## Example Session

```text
help
agents
agent agent-6338edfbe152
pwd
cd "C:\Users\Angelo\Downloads"
ls .
whoami
ps --include explorer
clipboard-get
download "C:\Users\Angelo\Downloads\notes.txt" ".\notes.txt"
upload ".\local.txt" "C:\Users\Angelo\Downloads\local.txt" --overwrite
```

---

## Safety Model

| Control | Behavior |
| --- | --- |
| Outbound polling | The agent calls the controller, so the agent machine does not need inbound ports. |
| HMAC auth | Agent requests use shared-secret HMAC-SHA256 verification. |
| Timestamp/nonce checks | Helps reject stale or replayed requests. |
| Allowed roots | File commands are restricted by `agentsettings.json`. |
| Delete guard rails | Sensitive system paths and root paths are blocked. |
| Hash checks | Upload/download payloads include SHA256 checks. |
| Shell timeout | `powershell`, `cmd`, and waited `run` commands are capped at 180 seconds. |

Still, do not leave this exposed forever like it is a production service. It is a lab tool. Treat it like one.

---

<details>
<summary><strong>Generated Files</strong></summary>

HomeAgent writes:

```text
%LOCALAPPDATA%\HomeCommandAgent\agentsettings.json
%LOCALAPPDATA%\HomeCommandAgent\pairing.txt
%LOCALAPPDATA%\HomeCommandAgent\logs\
```

LaptopController writes:

```text
controllersettings.json
logs\
```

</details>

<details>
<summary><strong>Advanced Setup</strong></summary>

Explicit controller init:

```powershell
LaptopController.exe --init --agent-id agent-xxxxxxxxxxxx --shared-secret <base64-secret>
```

Explicit agent init:

```powershell
HomeAgent.exe --init --controller-url https://example.ngrok-free.app
```

Custom controller listen URL:

```powershell
LaptopController.exe --listen http://127.0.0.1:8787
```

Startup folder launch:

```powershell
shell:startup
```

Put a shortcut to `HomeAgent.exe` there if you want it to run after login. Startup-folder launch requires a user session, so it will not run before someone signs in.

</details>

<details>
<summary><strong>Future Rewrite Notes</strong></summary>

The current version proved the basic workflow. If I keep going with this idea, the next version should probably stay honest about what this repo is: a Windows-first prototype.

Linux support would be better as part of a cleaner rewrite instead of being bolted onto the current agent. A shared protocol/controller with separate platform-specific agent modules would be much less painful.

| Idea | Why |
| --- | --- |
| Rust agent core | Smaller binaries, easier static-ish distribution, and a better fit if cross-platform support happens later. |
| Platform modules | Keep Windows-specific clipboard/process/file behavior separate from Linux implementations. |
| Tauri controller | Native desktop controller while keeping the React UI approach. |
| Protocol versioning | Old agents and new controllers should fail gracefully instead of getting weird. |
| Persistent storage | In-memory queues/results are fine for testing, not great long term. |
| Componentized frontend | `App.tsx` deserves retirement after this test drive. |
| Operator profiles/config | Move tunnel URLs, ports, defaults, and build-time options into cleaner config. |

So the path is probably:

1. Keep this version as the Windows proof of concept.
2. Clean up the agent/controller protocol.
3. Consider Linux support in the next architecture, not as a rushed patch here.

This repo did its job: it showed what works, what feels clunky, and what should be rebuilt properly next, and uhhh guard

</details>
