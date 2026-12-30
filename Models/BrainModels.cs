namespace Pebbles.Models;

public class Chat
{
    public string Id { get; set; } = "";
    public string Source { get; set; } = "";
    public string Session { get; set; } = "";
    public string Title { get; set; } = "";
    public string Project { get; set; } = "";
    public string Cwd { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime Updated { get; set; }
    public int Count { get; set; }
    public string Member { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Snippet { get; set; } = "";
    public string Line2 => string.IsNullOrEmpty(Snippet) ? Summary : Snippet;
    public string When => Updated.Year < 2001 ? "" : Updated.Date == DateTime.Today ? Updated.ToString("HH:mm")
        : Updated.Year == DateTime.Today.Year ? Updated.ToString("d MMM") : Updated.ToString("d MMM yyyy");
    public string From => Member == "" ? Source : $"{Member}, {Source}";
    public string FromCount => $"{From}, {Count:N0} message{(Count == 1 ? "" : "s")}";
    public string MsgBadge => $"{Count:N0}";
    public string SourceBg => Source switch
    {
        "Claude" or "Claude.ai" => "#FFF1E6",
        "Codex" or "ChatGPT" => "#E8F4FF",
        "Gemini" or "AI Studio" => "#F1EBFF",
        "Antigravity" => "#E4F8F0",
        "GitHub" or "LinkedIn" => "#EDF1F5",
        _ when Source.StartsWith("Phone", StringComparison.Ordinal) => "#E6F6F2",
        _ => "#EEF4F2"
    };
    public string SourceFg => Source switch
    {
        "Claude" or "Claude.ai" => "#9A4A12",
        "Codex" or "ChatGPT" => "#17548B",
        "Gemini" or "AI Studio" => "#5B34A6",
        "Antigravity" => "#0B6649",
        "GitHub" or "LinkedIn" => "#3B4A5A",
        _ when Source.StartsWith("Phone", StringComparison.Ordinal) => "#0B5D4E",
        _ => "#35534F"
    };
}

public record Msg(string Role, DateTime Ts, string Text, string Key);

public record ProjectInfo(string Name, int Chats, DateTime Updated)
{
    public string Kind => Services.Topics.Is(Name) ? "Topics" : "Projects";
    public string Info => $"{Chats} {(Chats == 1 ? "chat" : "chats")}";
}

public class VaultSecret
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Label { get; set; } = "";
    public string Category { get; set; } = "API Key";
    public string Value { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public string Service { get; set; } = "";
    public bool IsFile { get; set; }
    public string FileName { get; set; } = "";
    public string Project { get; set; } = "";
    public List<string> Places { get; set; } = new();
}

/// <summary>One line in projects.json. Lives in the user's data folder, never in the app.</summary>
public class ProjectRule
{
    public string Name { get; set; } = "";
    public string About { get; set; } = "";
    /// <summary>Other project names that belong to this one.</summary>
    public List<string> Aliases { get; set; } = new();
    /// <summary>Parts of a working folder path.</summary>
    public List<string> Folders { get; set; } = new();
    /// <summary>Words that point to this project in titles and messages.</summary>
    public List<string> Words { get; set; } = new();
}

/// <summary>One shared project with its private repository.</summary>
public class Team
{
    public string Repo { get; set; } = "";
    public string Project { get; set; } = "";
    public string As { get; set; } = "";
    public bool Join { get; set; }
    public bool Renew { get; set; }
    public bool Auto { get; set; }
    public DateTime? Last { get; set; }
    /// <summary>Only what the user sent one by one goes to this team, not the whole project.</summary>
    public bool Some { get; set; }
    /// <summary>Chats and messages sent one by one.</summary>
    public List<string> Add { get; set; } = new();
    /// <summary>GitHub names invited from here. They get the code without typing it, once their key is known.</summary>
    public List<string> Friends { get; set; } = new();
    /// <summary>The live server this team uses, from whoever has one. Empty: GitHub only.</summary>
    public string Live { get; set; } = "";
    /// <summary>Someone in the team has a Pebbles without the live way, so GitHub must stay quick for them.</summary>
    public bool Old { get; set; }
}

/// <summary>A folder with code and how the user wants it kept on GitHub.</summary>
public class CodeFolder
{
    public string Dir { get; set; } = "";
    public bool Auto { get; set; }
    public DateTime? Last { get; set; }
    /// <summary>Files Pebbles held back and the user sent anyway, with the content they had then.</summary>
    public List<string> Fine { get; set; } = new();
}

public class AppSettings
{
    /// <summary>The teams that are not open on the Team page.</summary>
    public List<Team> Teams { get; set; } = new();
    public string TeamRepo { get; set; } = "";
    public string TeamProject { get; set; } = "";
    public string TeamName { get; set; } = "";
    public bool TeamAuto { get; set; }
    public List<string> TeamSkip { get; set; } = new();
    /// <summary>The name the teammate gave the project, when it differs from the name here.</summary>
    public string TeamAs { get; set; } = "";
    public bool TeamJoin { get; set; }
    /// <summary>A new team code was made; the next sync locks everything with it.</summary>
    public bool TeamRenew { get; set; }
    public bool TeamSome { get; set; }
    public List<string> TeamAdd { get; set; } = new();
    public List<string> TeamFriends { get; set; } = new();
    public string TeamLive { get; set; } = "";
    public bool TeamOld { get; set; }
    /// <summary>The user's own live server: address, #, and the word that lets their teams in.</summary>
    public string LiveServer { get; set; } = "";
    /// <summary>The user does not want to be asked about a live server.</summary>
    public bool LiveLater { get; set; }
    /// <summary>Project folders whose code goes to GitHub from here.</summary>
    public List<CodeFolder> Code { get; set; } = new();
    /// <summary>The local AI that reads new chats: "4b", "9b", "file:path", "ollama:name", or empty.</summary>
    public string LocalAi { get; set; } = "";
    /// <summary>Time of day for it, like 02:00. Empty means only when asked.</summary>
    public string RefineAt { get; set; } = "";
    /// <summary>The user's own questions may use locked personal chats. Turned on with the Windows PIN.</summary>
    public bool AskPersonal { get; set; }
    public string RefineKey { get; set; } = "Ctrl+Alt+P";
    /// <summary>Look once a day for a new version.</summary>
    public bool SetupSeen { get; set; }
    public bool TellUpdates { get; set; } = true;
    public bool AutoInstallUpdates { get; set; }
    public DateTime? UpdateAt { get; set; }
    /// <summary>The newest version found, and the one the user has put away.</summary>
    public string UpdateNew { get; set; } = "";
    public string UpdateHidden { get; set; } = "";
    public DateTime? RefineLast { get; set; }
    /// <summary>A reading the user started and did not stop. It goes on when Pebbles opens again.</summary>
    public bool RefineOn { get; set; }
    /// <summary>Set when the user asks ChatGPT, Claude or Google for their data. From then on Pebbles looks for the file in Downloads.</summary>
    public DateTime? WebSince { get; set; }
    public DateTime? TeamLast { get; set; }
    public List<string> IgnoreTitles { get; set; } = new();
    public List<string> CodeScanRoots { get; set; } = new();
    /// <summary>Folders with chats of AI apps that keep them somewhere else than usual.</summary>
    public List<string> ChatFolders { get; set; } = new();
    public bool IdleCleanup { get; set; } = true;
    public bool AdvancedMcpTools { get; set; } = false;
    public string VaultCopyFormat { get; set; } = "lines";
}

public record CodeProject(string Root, string Name, string Kind, string Branch, int Files, int Symbols, int ChatCount, DateTime ScannedAt, string Summary = "");
public record CodeSymbol(string ProjectRoot, string Path, string Name, string Kind, string Signature, int Line, int Refs);

public record KgFact(
    string Id,
    string Project,
    string Section,
    string Subject,
    string Predicate,
    string Object,
    string FactText,
    string ValidFrom,
    string? ValidTo,
    string RecordedAt,
    string? InvalidatedAt,
    string SessionId,
    string Provenance5We);

public record CoreMemoryBlock(string BlockKey, string Project, string Section, string Content, int MaxChars, string UpdatedAt);

public record MemoryAuditEntry(long Id, string Ts, string Actor, string Op, string TargetTable, string TargetId, string BeforeJson, string AfterJson, bool RolledBack);
