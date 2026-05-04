import { FormEvent, KeyboardEvent, useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { IconType } from "react-icons";
import {
  FiActivity as Activity,
  FiArrowUp as ArrowUp,
  FiCheckCircle as CheckCircle2,
  FiChevronRight as ChevronRight,
  FiCircle as Circle,
  FiClipboard as ClipboardIcon,
  FiCornerDownRight as CornerDownRight,
  FiCopy as Copy,
  FiDownload as Download,
  FiExternalLink as ExternalLink,
  FiArrowRight as ArrowRight,
  FiFileText as FileText,
  FiFolder as Folder,
  FiFolderPlus as FolderPlus,
  FiHardDrive as HardDrive,
  FiClock as History,
  FiInfo as Info,
  FiLoader as Loader2,
  FiMonitor as Monitor,
  FiPlay as Play,
  FiRefreshCw as RefreshCw,
  FiSearch as Search,
  FiServer as Server,
  FiShield as Shield,
  FiTerminal as SquareTerminal,
  FiTrash2 as Trash2,
  FiUpload as Upload,
  FiXCircle as XCircle
} from "react-icons/fi";

type AgentStatus = {
  agentId: string;
  hostname: string;
  username: string;
  lastSeenAt: string;
  version: string;
};

type QueuedCommand = {
  commandId: string;
  rawCommand: string;
  queuedAt: string;
};

type DownloadPayload = {
  fileName: string;
  base64Content: string;
  sha256: string;
  length: number;
};

type CommandResult = {
  commandId: string;
  success: boolean;
  output: string;
  error: string;
  exitCode: number;
  finishedAt: string;
  exitAgent?: boolean;
  download?: DownloadPayload;
};

type FileEntry = {
  kind: "dir" | "file" | string;
  name: string;
  size: string;
};

type ProcessEntry = {
  pid: number;
  name: string;
  memory: string;
};

type ActivityItem = {
  id: string;
  at: Date;
  text: string;
  tone: "info" | "ok" | "fail";
};

type TabKey = "overview" | "files" | "console" | "processes" | "clipboard" | "transfers";

const tabs: Array<{ key: TabKey; label: string; icon: IconType }> = [
  { key: "overview", label: "Overview", icon: Monitor },
  { key: "files", label: "Files", icon: Folder },
  { key: "console", label: "Console", icon: SquareTerminal },
  { key: "processes", label: "Processes", icon: Activity },
  { key: "clipboard", label: "Clipboard", icon: ClipboardIcon },
  { key: "transfers", label: "Transfers", icon: HardDrive }
];

const quickCommands = [
  { label: "Status", command: "agent-status", icon: Shield },
  { label: "Whoami", command: "whoami", icon: Monitor },
  { label: "Drives", command: "drives", icon: HardDrive },
  { label: "PWD", command: "pwd", icon: Folder },
  { label: "Processes", command: "ps", icon: Activity },
  { label: "Clipboard", command: "clipboard-get", icon: ClipboardIcon }
];

const initialHistory = (): string[] => {
  try {
    return JSON.parse(localStorage.getItem("homecommand.commandHistory") ?? "[]");
  } catch {
    return [];
  }
};

export default function App() {
  const [agents, setAgents] = useState<AgentStatus[]>([]);
  const [selectedAgentId, setSelectedAgentId] = useState("");
  const [activeTab, setActiveTab] = useState<TabKey>("overview");
  const [results, setResults] = useState<CommandResult[]>([]);
  const [pendingCommands, setPendingCommands] = useState<Record<string, string>>({});
  const [commandHistory, setCommandHistory] = useState<string[]>(initialHistory);
  const [historyIndex, setHistoryIndex] = useState(-1);
  const [commandText, setCommandText] = useState("whoami");
  const [path, setPath] = useState(".");
  const [fileEntries, setFileEntries] = useState<FileEntry[]>([]);
  const [selectedEntry, setSelectedEntry] = useState<FileEntry | null>(null);
  const [fileFilter, setFileFilter] = useState("");
  const [processes, setProcesses] = useState<ProcessEntry[]>([]);
  const [processFilter, setProcessFilter] = useState("");
  const [clipboardText, setClipboardText] = useState("");
  const [downloadUrl, setDownloadUrl] = useState("");
  const [downloadPath, setDownloadPath] = useState("");
  const [downloadHash, setDownloadHash] = useState("");
  const [runPath, setRunPath] = useState("");
  const [runArgs, setRunArgs] = useState("");
  const [runCwd, setRunCwd] = useState("");
  const [selectedResultId, setSelectedResultId] = useState("");
  const [loadingFiles, setLoadingFiles] = useState(false);
  const [busyLabel, setBusyLabel] = useState("");
  const [toast, setToast] = useState("");
  const [activity, setActivity] = useState<ActivityItem[]>([]);
  const uploadInputRef = useRef<HTMLInputElement>(null);

  const selectedAgent = useMemo(
    () => agents.find((agent) => agent.agentId === selectedAgentId) ?? null,
    [agents, selectedAgentId]
  );
  const selectedResult = useMemo(
    () => results.find((result) => result.commandId === selectedResultId) ?? results[0] ?? null,
    [results, selectedResultId]
  );
  const onlineAgents = useMemo(
    () => agents.filter((agent) => agentHealth(agent).state === "online").length,
    [agents]
  );
  const failedResults = useMemo(() => results.filter((result) => !result.success).length, [results]);
  const downloads = useMemo(() => results.filter((result) => result.download).length, [results]);
  const filteredFiles = useMemo(() => {
    const query = fileFilter.trim().toLowerCase();
    if (!query) return fileEntries;
    return fileEntries.filter((entry) => entry.name.toLowerCase().includes(query));
  }, [fileEntries, fileFilter]);
  const filteredProcesses = useMemo(() => {
    const query = processFilter.trim().toLowerCase();
    if (!query) return processes;
    return processes.filter((process) => process.name.toLowerCase().includes(query) || String(process.pid).includes(query));
  }, [processes, processFilter]);

  const pushActivity = useCallback((text: string, tone: ActivityItem["tone"] = "info") => {
    setActivity((current) => [
      { id: crypto.randomUUID(), at: new Date(), text, tone },
      ...current.slice(0, 29)
    ]);
  }, []);

  const notify = useCallback((message: string, tone: ActivityItem["tone"] = "info") => {
    setToast(message);
    pushActivity(message, tone);
    window.setTimeout(() => setToast((current) => (current === message ? "" : current)), 3200);
  }, [pushActivity]);

  const loadAgents = useCallback(async () => {
    try {
      const nextAgents = await api<AgentStatus[]>("/ui/api/agents");
      setAgents(nextAgents);
      setSelectedAgentId((current) => {
        if (current && nextAgents.some((agent) => agent.agentId === current)) return current;
        return nextAgents[0]?.agentId ?? "";
      });
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }, [notify]);

  const loadResults = useCallback(async (agentId = selectedAgentId) => {
    if (!agentId) return;
    try {
      const nextResults = await api<CommandResult[]>(
        `/ui/api/results?agentId=${encodeURIComponent(agentId)}&limit=120`
      );
      setResults(nextResults);
      setSelectedResultId((current) => {
        if (current && nextResults.some((result) => result.commandId === current)) return current;
        return nextResults[0]?.commandId ?? "";
      });
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }, [notify, selectedAgentId]);

  const queue = useCallback(async (command: string) => {
    if (!selectedAgentId) throw new Error("No agent selected.");
    const queued = await api<QueuedCommand>("/ui/api/commands", {
      method: "POST",
      body: JSON.stringify({ agentId: selectedAgentId, command })
    });
    setPendingCommands((current) => ({ ...current, [queued.commandId]: command }));
    setCommandHistory((current) => rememberCommand(current, command));
    notify(`Queued ${command}`);
    return queued;
  }, [notify, selectedAgentId]);

  const waitForResult = useCallback(async (commandId: string, timeoutMs: number) => {
    const started = Date.now();
    while (Date.now() - started < timeoutMs) {
      try {
        const result = await api<CommandResult>(`/ui/api/results/${encodeURIComponent(commandId)}`);
        await loadResults();
        return result;
      } catch {
        await delay(700);
      }
    }
    throw new Error("Timed out waiting for command result.");
  }, [loadResults]);

  const browse = useCallback(async (nextPath = path) => {
    if (!selectedAgentId) return;
    setLoadingFiles(true);
    setSelectedEntry(null);
    setPath(nextPath || ".");
    try {
      const queued = await queue(`ls ${quoteArg(nextPath || ".")}`);
      const result = await waitForResult(queued.commandId, 20000);
      if (!result.success) throw new Error(result.error || "Could not list this folder.");
      setFileEntries(parseLs(result.output));
      notify(`Loaded ${nextPath || "."}`, "ok");
    } catch (error) {
      setFileEntries([]);
      notify(errorMessage(error), "fail");
    } finally {
      setLoadingFiles(false);
    }
  }, [notify, path, queue, selectedAgentId, waitForResult]);

  const loadInitialDirectory = useCallback(async () => {
    try {
      const queued = await queue("pwd");
      const result = await waitForResult(queued.commandId, 12000);
      const cwd = result.success ? firstLine(result.output) : "";
      await browse(cwd || ".");
    } catch {
      await browse(".");
    }
  }, [browse, queue, waitForResult]);

  useEffect(() => {
    loadAgents();
    const timer = window.setInterval(loadAgents, 5000);
    return () => window.clearInterval(timer);
  }, [loadAgents]);

  useEffect(() => {
    if (!selectedAgentId) return;
    loadResults(selectedAgentId);
    loadInitialDirectory();
  }, [selectedAgentId]);

  useEffect(() => {
    if (!selectedAgentId) return;
    const timer = window.setInterval(() => loadResults(selectedAgentId), 2500);
    return () => window.clearInterval(timer);
  }, [loadResults, selectedAgentId]);

  useEffect(() => {
    localStorage.setItem("homecommand.commandHistory", JSON.stringify(commandHistory.slice(0, 80)));
  }, [commandHistory]);

  async function submitCommand(event?: FormEvent) {
    event?.preventDefault();
    const command = commandText.trim();
    if (!command) return;
    try {
      await queue(command);
      setHistoryIndex(-1);
      await loadResults();
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function clearConsole() {
    if (!selectedAgentId) return;
    try {
      await api<{ cleared: number }>(`/ui/api/results?agentId=${encodeURIComponent(selectedAgentId)}`, {
        method: "DELETE"
      });
      setResults([]);
      setSelectedResultId("");
      notify("Console logs cleared.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function runQuick(command: string) {
    setCommandText(command);
    if (command === "ps") {
      await refreshProcesses();
      setActiveTab("processes");
      return;
    }
    if (command === "clipboard-get") {
      await getClipboard();
      setActiveTab("clipboard");
      return;
    }
    try {
      await queue(command);
      await loadResults();
      setActiveTab("console");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function refreshProcesses() {
    setBusyLabel("processes");
    try {
      const queued = await queue("ps");
      const result = await waitForResult(queued.commandId, 20000);
      if (!result.success) throw new Error(result.error || "Process listing failed.");
      setProcesses(parseProcesses(result.output));
      notify("Process list refreshed.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    } finally {
      setBusyLabel("");
    }
  }

  async function killProcess(pid: number) {
    if (!window.confirm(`Kill process ${pid}?`)) return;
    try {
      await queue(`kill-process --pid ${pid}`);
      notify(`Queued kill-process --pid ${pid}`);
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function getClipboard() {
    setBusyLabel("clipboard");
    try {
      const queued = await queue("clipboard-get");
      const result = await waitForResult(queued.commandId, 20000);
      if (!result.success) throw new Error(result.error || "Clipboard read failed.");
      setClipboardText(result.output);
      notify("Clipboard text loaded.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    } finally {
      setBusyLabel("");
    }
  }

  async function setClipboardRemote() {
    try {
      await queue(`clipboard-set ${quoteArg(clipboardText)}`);
      notify("Queued clipboard update.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function createFolder() {
    const name = window.prompt("Folder name");
    if (!name) return;
    try {
      const target = joinPath(path, name);
      await queue(`mkdir ${quoteArg(target)}`);
      await delay(900);
      await browse(path);
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function previewFile(entry = selectedEntry) {
    if (!entry || entry.kind === "dir") return;
    try {
      await queue(`read ${quoteArg(joinPath(path, entry.name))} --tail 65536`);
      setActiveTab("console");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function deleteEntry(entry = selectedEntry) {
    if (!entry) return;
    const target = joinPath(path, entry.name);
    if (!window.confirm(`Delete ${target}?`)) return;
    try {
      await queue(`delete ${quoteArg(target)}${entry.kind === "dir" ? " --recursive" : ""} --force`);
      await delay(900);
      await browse(path);
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function downloadFile(entry = selectedEntry) {
    if (!entry || entry.kind === "dir" || !selectedAgentId) return;
    const target = joinPath(path, entry.name);
    try {
      const queued = await api<QueuedCommand>("/ui/api/downloads", {
        method: "POST",
        body: JSON.stringify({ agentId: selectedAgentId, path: target })
      });
      setPendingCommands((current) => ({ ...current, [queued.commandId]: `download-file ${target}` }));
      notify(`Preparing ${entry.name}`);
      const result = await waitForResult(queued.commandId, 60000);
      if (!result.success || !result.download) throw new Error(result.error || "Download failed.");
      window.location.href = `/ui/api/downloads/${encodeURIComponent(queued.commandId)}`;
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function uploadFile(file: File | undefined) {
    if (!file || !selectedAgentId) return;
    const remotePath = joinPath(path, file.name);
    const form = new FormData();
    form.append("agentId", selectedAgentId);
    form.append("remotePath", remotePath);
    form.append("overwrite", "true");
    form.append("file", file);
    try {
      const queued = await api<QueuedCommand>("/ui/api/uploads", { method: "POST", body: form, json: false });
      setPendingCommands((current) => ({ ...current, [queued.commandId]: `upload-file ${remotePath}` }));
      notify(`Uploading ${file.name}`);
      await waitForResult(queued.commandId, 60000);
      await browse(path);
    } catch (error) {
      notify(errorMessage(error), "fail");
    } finally {
      if (uploadInputRef.current) uploadInputRef.current.value = "";
    }
  }

  async function submitDownloadUrl(event: FormEvent) {
    event.preventDefault();
    const url = downloadUrl.trim();
    const target = downloadPath.trim();
    if (!url || !target) return;
    const command = [
      "download-url",
      quoteArg(url),
      "--to",
      quoteArg(target),
      "--overwrite",
      downloadHash.trim() ? `--sha256 ${quoteArg(downloadHash.trim())}` : ""
    ].filter(Boolean).join(" ");
    try {
      await queue(command);
      notify("Queued remote URL download.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  async function submitRunFile(event: FormEvent) {
    event.preventDefault();
    if (!runPath.trim()) return;
    const command = [
      "run",
      quoteArg(runPath.trim()),
      runArgs.trim() ? `--args ${quoteArg(runArgs.trim())}` : "",
      runCwd.trim() ? `--cwd ${quoteArg(runCwd.trim())}` : "",
      "--wait",
      "--timeout 180"
    ].filter(Boolean).join(" ");
    try {
      await queue(command);
      notify("Queued run command.", "ok");
    } catch (error) {
      notify(errorMessage(error), "fail");
    }
  }

  function handleCommandKey(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "ArrowUp") {
      event.preventDefault();
      const nextIndex = Math.min(historyIndex + 1, commandHistory.length - 1);
      if (nextIndex >= 0) {
        setHistoryIndex(nextIndex);
        setCommandText(commandHistory[nextIndex]);
      }
    }
    if (event.key === "ArrowDown") {
      event.preventDefault();
      const nextIndex = Math.max(historyIndex - 1, -1);
      setHistoryIndex(nextIndex);
      setCommandText(nextIndex === -1 ? "" : commandHistory[nextIndex]);
    }
  }

  const canUseAgent = Boolean(selectedAgentId);

  return (
    <div className="hc-shell font-sans text-slate-100">
      <header className="hc-topbar">
        <div className="flex min-w-0 items-center gap-3">
          <div className="brand-mark">
            <Server className="h-5 w-5" />
          </div>
          <div className="min-w-0">
            <h1 className="text-lg font-semibold leading-none text-white">HomeCommand</h1>
            <div className="mt-1 flex min-w-0 items-center gap-2 font-mono text-xs text-slate-500">
              <span className="truncate">{selectedAgent?.hostname || selectedAgentId || "no-session"}</span>
              <span className="h-1 w-1 rounded-full bg-slate-700" />
              <span className="truncate">{selectedAgent?.username || "standby"}</span>
            </div>
          </div>
        </div>
      </header>

      <div className="grid h-[calc(100vh-68px)] min-h-0 grid-cols-[72px_310px_minmax(0,1fr)] overflow-hidden">
        <nav className="icon-rail">
          {tabs.map((tab) => {
            const Icon = tab.icon;
            return (
              <button
                key={tab.key}
                className={`rail-button ${activeTab === tab.key ? "rail-button-active" : ""}`}
                onClick={() => setActiveTab(tab.key)}
                title={tab.label}
              >
                <Icon className="h-5 w-5" />
                <span className="sr-only">{tab.label}</span>
              </button>
            );
          })}
        </nav>

        <aside className="session-pane">
          <div className="session-pane-head">
            <div>
              <p className="text-xs uppercase tracking-[0.18em] text-slate-500">Sessions</p>
              <h2 className="mt-1 text-sm font-semibold text-white">{agents.length} paired</h2>
            </div>
            <button className="icon-btn h-8 w-8" onClick={loadAgents} title="Refresh agents">
              <RefreshCw className="h-4 w-4" />
            </button>
          </div>

          <div className="grid grid-cols-3 gap-2 px-3 pb-3">
            <Metric label="Total" value={agents.length} />
            <Metric label="Live" value={onlineAgents} tone="ok" />
            <Metric label="Fail" value={failedResults} tone={failedResults > 0 ? "fail" : "muted"} />
          </div>

          <div className="scroll-region px-3">
            <div className="space-y-2">
              {agents.length === 0 ? (
                <div className="empty-pane">No paired agents yet.</div>
              ) : agents.map((agent) => (
                <button
                  key={agent.agentId}
                  className={`session-row ${agent.agentId === selectedAgentId ? "session-row-active" : ""}`}
                  onClick={() => setSelectedAgentId(agent.agentId)}
                >
                  <div className="flex items-center justify-between gap-2">
                    <span className="truncate text-sm font-semibold text-white">{agent.hostname || "Never seen"}</span>
                    <HealthDot agent={agent} />
                  </div>
                  <div className="mt-2 truncate font-mono text-xs text-slate-400">{agent.agentId}</div>
                  <div className="mt-1 truncate text-xs text-slate-500">{agent.username || "waiting for first poll"}</div>
                </button>
              ))}
            </div>
          </div>

          <div className="activity-dock">
            <div className="mb-2 text-xs uppercase tracking-[0.18em] text-slate-500">Event log</div>
            <div className="scroll-region space-y-2 pr-1">
              {activity.length === 0 ? (
                <div className="text-sm text-slate-600">No local UI activity yet.</div>
              ) : activity.map((item) => (
                <div key={item.id} className="event-row">
                  <span className={`mt-1 h-2 w-2 shrink-0 rounded-full ${toneClass(item.tone)}`} />
                  <div className="min-w-0">
                    <div className="truncate text-slate-300">{item.text}</div>
                    <div className="text-slate-600">{item.at.toLocaleTimeString()}</div>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </aside>

        <main className="workspace">
          <div className="section-shell">
          {activeTab === "overview" && (
            <div className="grid h-full min-h-0 gap-4 overflow-hidden xl:grid-cols-[minmax(0,1fr)_420px]">
              <section className="min-h-0 space-y-4 overflow-hidden">
                <div className="grid gap-3 md:grid-cols-[1.35fr_repeat(3,minmax(0,1fr))]">
                  <section className="panel p-4">
                    <div className="flex items-start justify-between gap-3">
                      <div className="min-w-0">
                        <p className="text-xs uppercase tracking-[0.16em] text-slate-500">Active session</p>
                        <h3 className="mt-2 truncate text-lg font-semibold text-white">{selectedAgent?.hostname || selectedAgentId || "No agent selected"}</h3>
                        <p className="mt-1 truncate font-mono text-xs text-slate-400">{selectedAgent?.username || "waiting for agent"}</p>
                      </div>
                      <HealthDot agent={selectedAgent ?? emptyAgent(selectedAgentId)} />
                    </div>
                  </section>
                  <StatPanel label="Sessions" value={agents.length} icon={Server} />
                  <StatPanel label="Online" value={onlineAgents} icon={CheckCircle2} tone="ok" />
                  <StatPanel label="Tasks" value={results.length} icon={History} />
                </div>
                <section className="panel p-4">
                  <div className="mb-3 flex items-center justify-between gap-3">
                    <div>
                      <h3 className="font-semibold text-white">Tasking</h3>
                      <p className="text-sm text-slate-500">Queue common tasks for the selected agent.</p>
                    </div>
                  </div>
                  <div className="grid gap-2 sm:grid-cols-2 xl:grid-cols-3">
                    {quickCommands.map((item) => {
                      const Icon = item.icon;
                      return (
                        <button
                          key={item.command}
                          className="task-card"
                          onClick={() => runQuick(item.command)}
                          disabled={!canUseAgent}
                        >
                          <span>
                            <span className="block text-sm font-medium text-white">{item.label}</span>
                            <span className="mt-1 block font-mono text-xs text-slate-500">{item.command}</span>
                          </span>
                          <Icon className="h-5 w-5 text-signal" />
                        </button>
                      );
                    })}
                  </div>
                </section>
                <RunPanel
                  runPath={runPath}
                  setRunPath={setRunPath}
                  runArgs={runArgs}
                  setRunArgs={setRunArgs}
                  runCwd={runCwd}
                  setRunCwd={setRunCwd}
                  onSubmit={submitRunFile}
                  disabled={!canUseAgent}
                />
              </section>
              <ResultsPanel
                results={results}
                selectedResult={selectedResult}
                pendingCommands={pendingCommands}
                title="Task Detail"
                onRefresh={() => loadResults()}
                onSelect={setSelectedResultId}
              />
            </div>
          )}

          {activeTab === "files" && (
            <section className="grid h-full min-h-0 gap-4 xl:grid-cols-[minmax(0,1fr)_360px]">
              <div className="panel flex min-h-0 flex-col overflow-hidden">
                <div className="flex shrink-0 flex-col gap-3 border-b border-line p-4 xl:flex-row xl:items-center xl:justify-between">
                  <div className="min-w-0">
                    <h3 className="font-semibold text-white">File Explorer</h3>
                    <p className="truncate font-mono text-xs text-slate-500">{path}</p>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    <button className="icon-btn" onClick={() => browse(parentPath(path))} disabled={!canUseAgent} title="Parent folder">
                      <ArrowUp className="h-4 w-4" />
                    </button>
                    <button className="icon-btn" onClick={() => browse(path)} disabled={!canUseAgent || loadingFiles} title="Refresh files">
                      <RefreshCw className={`h-4 w-4 ${loadingFiles ? "animate-spin" : ""}`} />
                    </button>
                    <button className="text-btn" onClick={createFolder} disabled={!canUseAgent}>
                      <FolderPlus className="h-4 w-4" />
                      New Folder
                    </button>
                    <button className="text-btn" onClick={() => uploadInputRef.current?.click()} disabled={!canUseAgent}>
                      <Upload className="h-4 w-4" />
                      Upload
                    </button>
                    <input
                      ref={uploadInputRef}
                      className="hidden"
                      type="file"
                      onChange={(event) => uploadFile(event.target.files?.[0])}
                    />
                  </div>
                </div>
                <PathCrumbs path={path} onBrowse={browse} disabled={!canUseAgent || loadingFiles} />
                <div className="grid shrink-0 gap-2 border-b border-line bg-ink-950/50 p-3 md:grid-cols-[minmax(0,1fr)_220px_auto]">
                  <input className="field font-mono" value={path} onChange={(event) => setPath(event.target.value)} spellCheck={false} />
                  <label className="relative">
                    <Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-600" />
                    <input className="field w-full pl-9" value={fileFilter} onChange={(event) => setFileFilter(event.target.value)} placeholder="Filter files" />
                  </label>
                  <button className="primary-btn" onClick={() => browse(path)} disabled={!canUseAgent || loadingFiles}>
                    Go
                  </button>
                </div>
                <div className="scroll-region">
                  <table className="w-full min-w-[640px] table-fixed text-left text-sm">
                    <thead className="table-head">
                      <tr>
                        <th className="w-[55%] px-4 py-3">Name</th>
                        <th className="w-[18%] px-4 py-3">Type</th>
                        <th className="px-4 py-3">Size</th>
                      </tr>
                    </thead>
                    <tbody>
                      {loadingFiles ? (
                        <EmptyRow text="Loading directory..." />
                      ) : filteredFiles.length === 0 ? (
                        <EmptyRow text={fileEntries.length === 0 ? "No files loaded." : "No files match the filter."} />
                      ) : filteredFiles.map((entry) => (
                        <tr
                          key={`${entry.kind}:${entry.name}`}
                          className={`table-row cursor-default ${
                            selectedEntry?.name === entry.name ? "!bg-signal/10" : ""
                          }`}
                          onClick={() => setSelectedEntry(entry)}
                          onDoubleClick={() => entry.kind === "dir" ? browse(joinPath(path, entry.name)) : previewFile(entry)}
                        >
                          <td className="truncate px-4 py-2.5">
                            <div className="flex min-w-0 items-center gap-2">
                              {entry.kind === "dir" ? <Folder className="h-4 w-4 shrink-0 text-amber-300" /> : <FileText className="h-4 w-4 shrink-0 text-slate-400" />}
                              <span className="truncate font-medium text-slate-100">{entry.name}</span>
                            </div>
                          </td>
                          <td className="px-4 py-2.5 text-slate-400">{entry.kind}</td>
                          <td className="px-4 py-2.5 font-mono text-xs text-slate-500">{entry.size || "-"}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </div>
              <FileInspector
                entry={selectedEntry}
                path={path}
                onOpen={() => selectedEntry?.kind === "dir" ? browse(joinPath(path, selectedEntry.name)) : previewFile()}
                onPreview={() => previewFile()}
                onDownload={() => downloadFile()}
                onDelete={() => deleteEntry()}
                disabled={!canUseAgent}
              />
            </section>
          )}

          {activeTab === "console" && (
            <section className="grid h-full min-h-0 gap-4 xl:grid-cols-[minmax(0,1fr)_380px]">
              <div className="terminal-panel">
                <div className="terminal-titlebar">
                  <div>
                    <h3 className="font-semibold text-white">Console</h3>
                    <p className="font-mono text-xs text-slate-500">{selectedAgent?.hostname || selectedAgentId || "no-session"}</p>
                  </div>
                  <div className="flex gap-2">
                    <button className="icon-btn" onClick={clearConsole} disabled={!canUseAgent} title="Clear console logs">
                      <Trash2 className="h-4 w-4" />
                    </button>
                    <button className="icon-btn" onClick={() => loadResults()} disabled={!canUseAgent} title="Refresh console">
                      <RefreshCw className="h-4 w-4" />
                    </button>
                  </div>
                </div>
                <ResultStream
                  results={results}
                  selectedId={selectedResult?.commandId ?? ""}
                  pendingCommands={pendingCommands}
                  onSelect={setSelectedResultId}
                />
                <form className="flex shrink-0 items-center gap-2 border-t border-slate-800 bg-black px-3 py-2" onSubmit={submitCommand}>
                  <span className="terminal-prompt">{selectedAgent?.hostname || "agent"} &gt;</span>
                  <input
                    className="terminal-input"
                    value={commandText}
                    onChange={(event) => setCommandText(event.target.value)}
                    onKeyDown={handleCommandKey}
                    placeholder="type a built-in command"
                    spellCheck={false}
                    disabled={!canUseAgent}
                  />
                  <button className="primary-btn" type="submit" disabled={!canUseAgent}>
                    <CornerDownRight className="h-4 w-4" />
                    Send
                  </button>
                </form>
              </div>
              <ResultsPanel
                results={results}
                selectedResult={selectedResult}
                pendingCommands={pendingCommands}
                title="Task Detail"
                onRefresh={() => loadResults()}
                onSelect={setSelectedResultId}
              />
            </section>
          )}

          {activeTab === "processes" && (
            <section className="panel flex h-full min-h-0 flex-col overflow-hidden">
              <div className="flex shrink-0 flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center lg:justify-between">
                <div>
                  <h3 className="font-semibold text-white">Processes</h3>
                  <p className="text-sm text-slate-500">Review running processes and terminate by PID when needed.</p>
                </div>
                <div className="flex flex-wrap gap-2">
                  <label className="relative">
                    <Search className="pointer-events-none absolute left-3 top-2.5 h-4 w-4 text-slate-600" />
                    <input className="field w-60 pl-9" value={processFilter} onChange={(event) => setProcessFilter(event.target.value)} placeholder="Filter process" />
                  </label>
                  <button className="primary-btn" onClick={refreshProcesses} disabled={!canUseAgent || busyLabel === "processes"}>
                    {busyLabel === "processes" ? <Loader2 className="h-4 w-4 animate-spin" /> : <RefreshCw className="h-4 w-4" />}
                    Refresh
                  </button>
                </div>
              </div>
              <div className="scroll-region">
                <table className="w-full min-w-[680px] table-fixed text-left text-sm">
                  <thead className="table-head">
                    <tr>
                      <th className="w-32 px-4 py-3">PID</th>
                      <th className="px-4 py-3">Name</th>
                      <th className="w-40 px-4 py-3">Memory</th>
                      <th className="w-28 px-4 py-3">Action</th>
                    </tr>
                  </thead>
                  <tbody>
                    {filteredProcesses.length === 0 ? (
                      <EmptyRow text="Refresh processes to populate this table." colSpan={4} />
                    ) : filteredProcesses.map((process) => (
                      <tr key={`${process.pid}:${process.name}`} className="table-row">
                        <td className="px-4 py-2.5 font-mono text-xs text-slate-300">{process.pid}</td>
                        <td className="truncate px-4 py-2.5 text-slate-100">{process.name}</td>
                        <td className="px-4 py-2.5 font-mono text-xs text-slate-500">{process.memory}</td>
                        <td className="px-4 py-2.5">
                          <button className="danger-btn h-8 px-2" onClick={() => killProcess(process.pid)}>
                            <Trash2 className="h-4 w-4" />
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>
          )}

          {activeTab === "clipboard" && (
            <section className="grid h-full min-h-0 gap-4 xl:grid-cols-[minmax(0,1fr)_360px]">
              <div className="panel flex min-h-0 flex-col p-4">
                <div className="mb-3 flex items-center justify-between gap-3">
                  <div>
                    <h3 className="font-semibold text-white">Clipboard</h3>
                    <p className="text-sm text-slate-500">Read or replace text on the selected agent.</p>
                  </div>
                  <button className="text-btn" onClick={getClipboard} disabled={!canUseAgent || busyLabel === "clipboard"}>
                    {busyLabel === "clipboard" ? <Loader2 className="h-4 w-4 animate-spin" /> : <ClipboardIcon className="h-4 w-4" />}
                    Get
                  </button>
                </div>
                <textarea
                  className="textarea-field min-h-0 flex-1"
                  value={clipboardText}
                  onChange={(event) => setClipboardText(event.target.value)}
                  placeholder="Remote clipboard text"
                  spellCheck={false}
                />
                <div className="mt-3 flex flex-wrap gap-2">
                  <button className="primary-btn" onClick={setClipboardRemote} disabled={!canUseAgent}>
                    <ArrowRight className="h-4 w-4" />
                    Set Remote Clipboard
                  </button>
                  <button className="text-btn" onClick={() => navigator.clipboard.writeText(clipboardText)}>
                    <Copy className="h-4 w-4" />
                    Copy Local
                  </button>
                </div>
              </div>
              <HelpPanel />
            </section>
          )}

          {activeTab === "transfers" && (
            <section className="grid h-full min-h-0 gap-4 overflow-hidden xl:grid-cols-2">
              <form className="panel p-4" onSubmit={submitDownloadUrl}>
                <h3 className="font-semibold text-white">Remote URL Download</h3>
                <p className="mt-1 text-sm text-slate-500">Tell the agent to download an HTTP(S) URL directly into an allowed path.</p>
                <div className="mt-4 space-y-3">
                  <input className="field w-full" value={downloadUrl} onChange={(event) => setDownloadUrl(event.target.value)} placeholder="https://example.com/file.zip" />
                  <input className="field w-full font-mono" value={downloadPath} onChange={(event) => setDownloadPath(event.target.value)} placeholder="C:\\Users\\Angelo\\Downloads\\file.zip" />
                  <input className="field w-full font-mono" value={downloadHash} onChange={(event) => setDownloadHash(event.target.value)} placeholder="Optional SHA256" />
                  <button className="primary-btn" type="submit" disabled={!canUseAgent}>
                    <Download className="h-4 w-4" />
                    Queue Download
                  </button>
                </div>
              </form>
              <section className="panel p-4">
                <h3 className="font-semibold text-white">Recent Transfer Results</h3>
                <div className="mt-4 space-y-2">
                  {results.filter((result) => result.download || commandLabel(result, pendingCommands).includes("upload-file") || commandLabel(result, pendingCommands).includes("download")).slice(0, 8).map((result) => (
                    <button
                      key={result.commandId}
                      className="flex w-full items-center justify-between gap-3 rounded-lg border border-line bg-ink-850 p-3 text-left hover:border-signal/60"
                      onClick={() => {
                        setSelectedResultId(result.commandId);
                        setActiveTab("console");
                      }}
                    >
                      <span className="min-w-0">
                        <span className="block truncate font-mono text-xs text-slate-200">{commandLabel(result, pendingCommands)}</span>
                        <span className="mt-1 block text-xs text-slate-500">{new Date(result.finishedAt).toLocaleString()}</span>
                      </span>
                      {result.success ? <CheckCircle2 className="h-5 w-5 shrink-0 text-signal" /> : <XCircle className="h-5 w-5 shrink-0 text-fail" />}
                    </button>
                  ))}
                </div>
              </section>
            </section>
          )}
          </div>
        </main>
      </div>

      {toast && (
        <div className="fixed bottom-4 right-4 z-50 max-w-md rounded-lg border border-line bg-ink-800 px-4 py-3 text-sm text-slate-100 shadow-glow">
          {toast}
        </div>
      )}
    </div>
  );
}

function Metric({ label, value, tone = "muted" }: { label: string; value: number; tone?: "ok" | "fail" | "muted" }) {
  const color = tone === "ok" ? "text-signal" : tone === "fail" ? "text-fail" : "text-slate-100";
  return (
    <div className="rounded-lg border border-line bg-ink-900 p-2">
      <div className={`text-lg font-semibold ${color}`}>{value}</div>
      <div className="text-[11px] uppercase tracking-wide text-slate-600">{label}</div>
    </div>
  );
}

function StatPanel({ label, value, icon: Icon, tone = "muted" }: { label: string; value: number; icon: IconType; tone?: "ok" | "muted" }) {
  return (
    <section className="panel p-4">
      <div className="flex items-center justify-between">
        <span className="text-sm text-slate-500">{label}</span>
        <Icon className={`h-5 w-5 ${tone === "ok" ? "text-signal" : "text-slate-500"}`} />
      </div>
      <div className="mt-3 text-3xl font-semibold text-white">{value}</div>
    </section>
  );
}

function HealthDot({ agent }: { agent: AgentStatus }) {
  const health = agentHealth(agent);
  const className = health.state === "online" ? "text-signal" : health.state === "stale" ? "text-warn" : "text-slate-600";
  return <Circle className={`h-3 w-3 fill-current ${className}`} aria-label={health.label} />;
}

function ResultsPanel({
  results,
  selectedResult,
  pendingCommands,
  title = "Task Detail",
  onRefresh,
  onSelect
}: {
  results: CommandResult[];
  selectedResult: CommandResult | null;
  pendingCommands: Record<string, string>;
  title?: string;
  onRefresh: () => void;
  onSelect: (id: string) => void;
}) {
  return (
    <aside className="panel flex h-full min-h-0 flex-col overflow-hidden">
      <div className="flex shrink-0 items-center justify-between border-b border-line p-4">
        <div>
          <h3 className="font-semibold text-white">{title}</h3>
          <p className="text-sm text-slate-500">{results.length} retained tasks</p>
        </div>
        <button className="icon-btn" onClick={onRefresh} title="Refresh results">
          <RefreshCw className="h-4 w-4" />
        </button>
      </div>
      {selectedResult ? (
        <div className="flex min-h-0 flex-1 flex-col">
          <div className="shrink-0 border-b border-line p-4">
            <div className="mb-2 flex items-center gap-2">
              {selectedResult.success ? <CheckCircle2 className="h-5 w-5 text-signal" /> : <XCircle className="h-5 w-5 text-fail" />}
              <span className="font-semibold text-white">{selectedResult.success ? "Success" : "Failed"}</span>
              <span className="chip ml-auto">exit {selectedResult.exitCode}</span>
            </div>
            <div className="break-all font-mono text-xs text-slate-400">{commandLabel(selectedResult, pendingCommands)}</div>
            <div className="mt-2 text-xs text-slate-600">{new Date(selectedResult.finishedAt).toLocaleString()}</div>
          </div>
          <pre className="mono-scroll min-h-0 flex-1 overflow-auto whitespace-pre-wrap break-words p-4 font-mono text-xs leading-5 text-slate-200">
            {resultText(selectedResult)}
          </pre>
          <div className="grid max-h-48 shrink-0 gap-2 overflow-auto border-t border-line p-3 mono-scroll">
            {results.slice(0, 20).map((result) => (
              <button
                key={result.commandId}
                className={`rounded-md border p-2 text-left text-xs ${result.commandId === selectedResult.commandId ? "border-signal/60 bg-signal/10" : "border-line bg-ink-850 hover:border-slate-500"}`}
                onClick={() => onSelect(result.commandId)}
              >
                <div className="flex items-center gap-2">
                  {result.success ? <CheckCircle2 className="h-3.5 w-3.5 text-signal" /> : <XCircle className="h-3.5 w-3.5 text-fail" />}
                  <span className="truncate font-mono text-slate-300">{commandLabel(result, pendingCommands)}</span>
                </div>
              </button>
            ))}
          </div>
        </div>
      ) : (
        <div className="p-4 text-sm text-slate-500">No command results yet.</div>
      )}
    </aside>
  );
}

function ResultStream({
  results,
  selectedId,
  pendingCommands,
  onSelect
}: {
  results: CommandResult[];
  selectedId: string;
  pendingCommands: Record<string, string>;
  onSelect: (id: string) => void;
}) {
  const outputRef = useRef<HTMLDivElement>(null);
  const orderedResults = useMemo(
    () => [...results].sort((left, right) => new Date(left.finishedAt).getTime() - new Date(right.finishedAt).getTime()),
    [results]
  );

  useEffect(() => {
    const output = outputRef.current;
    if (output) {
      output.scrollTop = output.scrollHeight;
    }
  }, [orderedResults.length]);

  return (
    <div className="terminal-output" ref={outputRef}>
      {results.length === 0 ? (
        <div className="p-4 font-mono text-sm text-slate-500">No task output yet. Queue a command to begin.</div>
      ) : orderedResults.map((result) => (
        <article
          key={result.commandId}
          className={`terminal-entry cursor-pointer ${selectedId === result.commandId ? "terminal-entry-active" : ""}`}
          onClick={() => onSelect(result.commandId)}
        >
          <div className="terminal-command-line">
            <span className="terminal-prompt">$</span>
            <span className="terminal-command-text">{commandLabel(result, pendingCommands)}</span>
            <span className={result.success ? "terminal-status-ok" : "terminal-status-fail"}>
              [{result.success ? "ok" : "failed"}:{result.exitCode}]
            </span>
          </div>
          <pre className="terminal-pre">{resultText(result)}</pre>
        </article>
      ))}
    </div>
  );
}

function PathCrumbs({
  path,
  onBrowse,
  disabled
}: {
  path: string;
  onBrowse: (path: string) => void;
  disabled: boolean;
}) {
  const parts = pathBreadcrumbs(path);
  return (
    <div className="flex shrink-0 items-center gap-1 overflow-x-auto border-b border-line bg-ink-950/70 px-3 py-2 mono-scroll">
      {parts.length === 0 ? (
        <span className="font-mono text-xs text-slate-500">.</span>
      ) : parts.map((part, index) => (
        <div key={`${part.path}:${index}`} className="flex shrink-0 items-center gap-1">
          {index > 0 && <ChevronRight className="h-3.5 w-3.5 text-slate-700" />}
          <button
            className="rounded px-2 py-1 font-mono text-xs text-slate-300 hover:bg-ink-800 hover:text-white disabled:opacity-50"
            onClick={() => onBrowse(part.path)}
            disabled={disabled}
            title={part.path}
          >
            {part.label}
          </button>
        </div>
      ))}
    </div>
  );
}

function FileInspector({
  entry,
  path,
  onOpen,
  onPreview,
  onDownload,
  onDelete,
  disabled
}: {
  entry: FileEntry | null;
  path: string;
  onOpen: () => void;
  onPreview: () => void;
  onDownload: () => void;
  onDelete: () => void;
  disabled: boolean;
}) {
  return (
    <aside className="panel flex h-full min-h-0 flex-col overflow-hidden">
      <div className="shrink-0 border-b border-line p-4">
        <h3 className="font-semibold text-white">Selection</h3>
        <p className="mt-1 text-sm text-slate-500">Actions for the highlighted entry.</p>
      </div>
      {entry ? (
        <div className="scroll-region p-4">
          <div className="mb-4 flex items-center gap-3">
            <div className="flex h-11 w-11 shrink-0 items-center justify-center rounded-md border border-line bg-ink-850">
              {entry.kind === "dir" ? <Folder className="h-5 w-5 text-amber-300" /> : <FileText className="h-5 w-5 text-slate-400" />}
            </div>
            <div className="min-w-0">
              <div className="truncate font-medium text-white">{entry.name}</div>
              <div className="mt-1 text-xs uppercase tracking-[0.14em] text-slate-600">{entry.kind}</div>
            </div>
          </div>

          <div className="space-y-3 rounded-md border border-line bg-ink-950 p-3">
            <div>
              <div className="text-xs uppercase tracking-[0.14em] text-slate-600">Path</div>
              <div className="mt-1 break-all font-mono text-xs text-slate-300">{joinPath(path, entry.name)}</div>
            </div>
            <div className="grid grid-cols-2 gap-2">
              <div>
                <div className="text-xs uppercase tracking-[0.14em] text-slate-600">Type</div>
                <div className="mt-1 text-sm text-slate-200">{entry.kind}</div>
              </div>
              <div>
                <div className="text-xs uppercase tracking-[0.14em] text-slate-600">Size</div>
                <div className="mt-1 font-mono text-sm text-slate-200">{entry.size || "-"}</div>
              </div>
            </div>
          </div>

          <div className="mt-4 grid gap-2">
            <button className="primary-btn justify-center" onClick={onOpen} disabled={disabled}>
              <ExternalLink className="h-4 w-4" />
              {entry.kind === "dir" ? "Open Folder" : "Preview"}
            </button>
            {entry.kind !== "dir" && (
              <>
                <button className="text-btn justify-center" onClick={onPreview} disabled={disabled}>
                  <FileText className="h-4 w-4" />
                  Tail File
                </button>
                <button className="text-btn justify-center" onClick={onDownload} disabled={disabled}>
                  <Download className="h-4 w-4" />
                  Download
                </button>
              </>
            )}
            <button className="danger-btn justify-center" onClick={onDelete} disabled={disabled}>
              <Trash2 className="h-4 w-4" />
              Delete
            </button>
          </div>
        </div>
      ) : (
        <div className="m-4 flex min-h-0 flex-1 items-center justify-center rounded-md border border-dashed border-line bg-ink-950 text-center text-sm text-slate-500">
          Select a file or folder.
        </div>
      )}
    </aside>
  );
}

function RunPanel({
  runPath,
  setRunPath,
  runArgs,
  setRunArgs,
  runCwd,
  setRunCwd,
  onSubmit,
  disabled
}: {
  runPath: string;
  setRunPath: (value: string) => void;
  runArgs: string;
  setRunArgs: (value: string) => void;
  runCwd: string;
  setRunCwd: (value: string) => void;
  onSubmit: (event: FormEvent) => void;
  disabled: boolean;
}) {
  return (
    <form className="panel p-4" onSubmit={onSubmit}>
      <h3 className="font-semibold text-white">Launch Program</h3>
      <p className="mt-1 text-sm text-slate-500">Start an approved executable and wait up to 180 seconds.</p>
      <div className="mt-4 grid gap-3 md:grid-cols-2">
        <input className="field font-mono md:col-span-2" value={runPath} onChange={(event) => setRunPath(event.target.value)} placeholder="Path to executable" />
        <input className="field font-mono" value={runArgs} onChange={(event) => setRunArgs(event.target.value)} placeholder="Arguments" />
        <input className="field font-mono" value={runCwd} onChange={(event) => setRunCwd(event.target.value)} placeholder="Working directory" />
      </div>
      <button className="primary-btn mt-3" type="submit" disabled={disabled}>
        <Play className="h-4 w-4" />
        Queue Launch
      </button>
    </form>
  );
}

function HelpPanel() {
  return (
    <aside className="panel p-4">
      <div className="mb-3 flex items-center gap-2">
        <Info className="h-5 w-5 text-signal" />
        <h3 className="font-semibold text-white">Available Actions</h3>
      </div>
      <div className="space-y-3 text-sm text-slate-400">
        <p>This interface queues the administrative actions exposed by HomeAgent. File operations still respect the configured allowed roots and delete rules.</p>
        <p>Use Console for command options that are not represented as form controls.</p>
      </div>
    </aside>
  );
}

function EmptyRow({ text, colSpan = 3 }: { text: string; colSpan?: number }) {
  return (
    <tr>
      <td className="px-4 py-12 text-center text-sm text-slate-500" colSpan={colSpan}>{text}</td>
    </tr>
  );
}

async function api<T>(url: string, options: RequestInit & { json?: boolean } = {}): Promise<T> {
  const init: RequestInit = { ...options, headers: { ...(options.headers || {}) } };
  if (options.body && options.json !== false) {
    init.headers = { ...init.headers, "Content-Type": "application/json" };
  }
  const response = await fetch(url, init);
  if (!response.ok) {
    throw new Error((await response.text()) || `${response.status} ${response.statusText}`);
  }
  return response.json() as Promise<T>;
}

function parseLs(output: string): FileEntry[] {
  if (!output.trim()) return [];
  return output.split(/\r?\n/)
    .filter(Boolean)
    .map((line) => {
      const [kind, name, size = ""] = line.split("\t");
      return { kind: kind.trim(), name: name || "", size };
    })
    .filter((entry) => entry.name);
}

function parseProcesses(output: string): ProcessEntry[] {
  if (!output.trim()) return [];
  return output.split(/\r?\n/)
    .filter(Boolean)
    .map((line) => {
      const [pidText, name, memory = ""] = line.split("\t");
      return { pid: Number(pidText), name: name || "", memory };
    })
    .filter((process) => Number.isFinite(process.pid) && process.name);
}

function quoteArg(value: string) {
  return `"${String(value).replaceAll("\\", "\\\\").replaceAll("\"", "\\\"")}"`;
}

function joinPath(base: string, name: string) {
  if (!base || base === ".") return name;
  const slash = base.includes("\\") ? "\\" : "/";
  return `${base.replace(/[\\/]$/, "")}${slash}${name}`;
}

function parentPath(value: string) {
  if (!value || value === ".") return ".";
  const normalized = value.replace(/[\\/]$/, "");
  if (/^[a-zA-Z]:$/.test(normalized)) return normalized + "\\";
  const index = Math.max(normalized.lastIndexOf("\\"), normalized.lastIndexOf("/"));
  if (index <= 0) return ".";
  if (/^[a-zA-Z]:$/.test(normalized.slice(0, index))) return normalized.slice(0, index) + "\\";
  return normalized.slice(0, index);
}

function firstLine(value: string) {
  return value.split(/\r?\n/).map((line) => line.trim()).find(Boolean) ?? "";
}

function pathBreadcrumbs(value: string) {
  const normalized = (value || ".").replace(/[\\/]+$/, "");
  if (!normalized || normalized === ".") return [];

  const separator = normalized.includes("\\") ? "\\" : "/";
  const parts = normalized.split(/[\\/]+/).filter(Boolean);
  if (parts.length === 0) return [];

  const crumbs: Array<{ label: string; path: string }> = [];
  let current = "";

  parts.forEach((part, index) => {
    if (index === 0 && /^[a-zA-Z]:$/.test(part)) {
      current = part + "\\";
      crumbs.push({ label: current, path: current });
      return;
    }

    if (!current) {
      current = normalized.startsWith(separator) ? separator + part : part;
    } else {
      current = current.endsWith("\\") || current.endsWith("/")
        ? current + part
        : current + separator + part;
    }

    crumbs.push({ label: part, path: current });
  });

  return crumbs;
}

function delay(ms: number) {
  return new Promise((resolve) => window.setTimeout(resolve, ms));
}

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : String(error);
}

function rememberCommand(history: string[], command: string) {
  return [command, ...history.filter((item) => item !== command)].slice(0, 80);
}

function commandLabel(result: CommandResult, pendingCommands: Record<string, string>) {
  return pendingCommands[result.commandId] ?? result.commandId;
}

function resultText(result: CommandResult) {
  return [result.output, result.error].filter(Boolean).join("\n") || "(no output)";
}

function agentHealth(agent: AgentStatus) {
  if (!agent.lastSeenAt || agent.lastSeenAt.startsWith("0001-01-01")) {
    return { state: "offline", label: "never seen" };
  }
  const seconds = (Date.now() - new Date(agent.lastSeenAt).getTime()) / 1000;
  if (seconds <= 15) return { state: "online", label: "online" };
  if (seconds <= 60) return { state: "stale", label: "stale" };
  return { state: "offline", label: "offline" };
}

function agentSubtitle(agent: AgentStatus | null) {
  if (!agent) return "Select an agent to begin.";
  const health = agentHealth(agent);
  const host = agent.hostname ? `${agent.hostname}\\${agent.username}` : "waiting for first poll";
  const seen = health.state === "offline" && health.label === "never seen"
    ? "never seen"
    : `last seen ${new Date(agent.lastSeenAt).toLocaleString()}`;
  return `${host} - ${seen}`;
}

function emptyAgent(agentId: string): AgentStatus {
  return {
    agentId,
    hostname: "",
    username: "",
    lastSeenAt: "0001-01-01T00:00:00+00:00",
    version: ""
  };
}

function toneClass(tone: ActivityItem["tone"]) {
  if (tone === "ok") return "bg-signal";
  if (tone === "fail") return "bg-fail";
  return "bg-slate-500";
}
