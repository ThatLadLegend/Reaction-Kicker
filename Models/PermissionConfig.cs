namespace ZodiacBot.Models;

/// <summary>Permission level system. Levels are ordered low → high (e.g. Moderator → Admin).</summary>
public class PermissionConfig
{
    /// <summary>Ordered list of level names, from lowest to highest privilege.</summary>
    public List<string> LevelOrder { get; set; } = new()
    {
        "Moderator", "Admin"
    };

    /// <summary>Maps level name → list of Discord role IDs that grant it.</summary>
    public Dictionary<string, List<ulong>> LevelRoles { get; set; } = new()
    {
        ["Moderator"] = new(),
        ["Admin"]     = new()
    };

    /// <summary>Maps slash-command ID string → minimum required level.</summary>
    public Dictionary<string, string> CommandLevels { get; set; } = new()
    {
        // ── Admin: permission management ──────────────────────────────
        ["admin.levels.add"]          = "Admin",
        ["admin.levels.remove"]       = "Admin",
        ["admin.levels.list"]         = "Admin",
        ["admin.perms.set"]           = "Admin",
        ["admin.perms.add-role"]      = "Admin",
        ["admin.perms.remove-role"]   = "Admin",
        ["admin.logs.set"]            = "Admin",
        ["admin.logs.clear"]          = "Admin",
        ["admin.logs.list"]           = "Admin",

        // ── Config: verification setup ────────────────────────────────
        ["config.verification.set-channel"]   = "Admin",
        ["config.verification.set-timeout"]   = "Admin",
        ["config.verification.set-action"]    = "Admin",
        ["config.verification.set-role"]      = "Admin",
        ["config.verification.set-grace"]     = "Admin",
        ["config.verification.add-bypass-role"] = "Admin",
        ["config.verification.remove-bypass-role"] = "Admin",
        ["config.verification.enable"]        = "Admin",
        ["config.verification.disable"]       = "Admin",
        ["config.verification.status"]        = "Moderator",

        // ── Verification: operational commands ───────────────────────
        ["verification.stats"]          = "Moderator",
        ["verification.simulate-join"]  = "Admin",
        ["verification.cancel-timer"]   = "Admin",
    };
}
