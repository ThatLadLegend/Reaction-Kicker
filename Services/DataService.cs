using Disqord;
using Disqord.Gateway;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using ZodiacBot.Models;

namespace ZodiacBot.Services;

/// <summary>Provides all persistence operations — Save/Load, permission helpers, and schema upgrade via EnsureDefaults.</summary>
public class DataService
{
    private readonly ILogger<DataService> _logger;
    private readonly string _dataPath;
    private BotData _data;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented              = true,
        PropertyNameCaseInsensitive = true,
        // Required so FailureAction enum round-trips as string
        Converters                 = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public DataService(ILogger<DataService> logger)
    {
        _logger   = logger;
        _dataPath = Path.Combine(AppContext.BaseDirectory, "data.json");

        if (File.Exists(_dataPath))
        {
            try
            {
                var json = File.ReadAllText(_dataPath);
                _data = JsonSerializer.Deserialize<BotData>(json, _jsonOptions) ?? new BotData();
                var upgraded = EnsureDefaults(_data);
                if (upgraded)
                {
                    Save();
                    _logger.LogInformation("Upgraded data.json schema defaults at {Path}", _dataPath);
                }
                _logger.LogInformation("Loaded data from {Path}", _dataPath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load data.json, starting fresh");
                _data = new BotData();
            }
        }
        else
        {
            _data = new BotData();
            Save();
            _logger.LogInformation("Created new data.json at {Path}", _dataPath);
        }
    }

    // ── Permissions ────────────────────────────────────────────────────────

    public record PermissionResult(bool IsAllowed, string? RequiredLevel = null, List<ulong>? GrantingRoles = null);

    public PermissionConfig GetPermConfig() => _data.Perms;

    public bool HasPermission(IMember member, string commandName)
        => CheckPermission(member, commandName).IsAllowed;

    public PermissionResult CheckPermission(IMember member, string commandName)
    {
        var perms = _data.Perms;

        if (perms.CommandLevels.TryGetValue(commandName, out var requiredLevel) && !string.IsNullOrEmpty(requiredLevel))
        {
            int requiredIndex = perms.LevelOrder.IndexOf(requiredLevel);
            if (requiredIndex >= 0)
            {
                var memberRoles    = member.RoleIds.ToHashSet();
                var allValidRoleIds = new List<ulong>();
                bool userHasValidRole = false;

                for (int i = requiredIndex; i < perms.LevelOrder.Count; i++)
                {
                    var levelName = perms.LevelOrder[i];
                    if (perms.LevelRoles.TryGetValue(levelName, out var roles))
                    {
                        allValidRoleIds.AddRange(roles);
                        if (roles.Any(r => memberRoles.Contains(r)))
                            userHasValidRole = true;
                    }
                }

                if (userHasValidRole) return new PermissionResult(true);

                if (member.CalculateGuildPermissions().HasFlag(Permissions.Administrator))
                    return new PermissionResult(true);

                _logger.LogWarning("Permission DENIED: {User} tried to use /{Command}", member.Tag, commandName);
                return new PermissionResult(false, requiredLevel, allValidRoleIds.Distinct().ToList());
            }
        }

        if (member.CalculateGuildPermissions().HasFlag(Permissions.Administrator))
            return new PermissionResult(true);

        return new PermissionResult(true);
    }

    public bool IsBypassed(ulong guildId, IMember member)
    {
        // 1. Admins always bypass regardless of role
        if (member.CalculateGuildPermissions().HasFlag(Permissions.Administrator))
            return true;

        // 2. User is explicitly marked in permission system
        var memberRoleIds = member.RoleIds;
        foreach (var roles in _data.Perms.LevelRoles.Values)
        {
            if (roles.Any(r => memberRoleIds.Contains(r)))
                return true;
        }

        // 3. Configured bypass role
        var cfg = GetGuildConfig(guildId);
        if (cfg != null && cfg.BypassRoleIds.Any(r => memberRoleIds.Contains(r)))
            return true;

        return false;
    }

    public void AddLevel(string name)
    {
        if (_data.Perms.LevelOrder.Contains(name)) return;
        _data.Perms.LevelOrder.Add(name);
        _data.Perms.LevelRoles[name] = new List<ulong>();
        _logger.LogInformation("Added Permission Level: {Level}", name);
        Save();
    }

    public bool RemoveLevel(string name)
    {
        if (!_data.Perms.LevelOrder.Remove(name)) return false;
        _data.Perms.LevelRoles.Remove(name);
        _logger.LogWarning("Removed Permission Level: {Level}", name);
        Save();
        return true;
    }

    public void SetCommandLevel(string commandId, string level)
    {
        _data.Perms.CommandLevels[commandId] = level;
        _logger.LogInformation("Command {Cmd} set to Level {Lvl}", commandId, level);
        Save();
    }

    public bool AddLevelRole(string level, ulong roleId)
    {
        if (!_data.Perms.LevelRoles.TryGetValue(level, out var roles)) return false;
        if (!roles.Contains(roleId))
        {
            roles.Add(roleId);
            _logger.LogInformation("Added Role {Role} to Level {Lvl}", roleId, level);
            Save();
        }
        return true;
    }

    public bool RemoveLevelRole(string level, ulong roleId)
    {
        if (_data.Perms.LevelRoles.TryGetValue(level, out var roles) && roles.Remove(roleId))
        {
            _logger.LogInformation("Removed Role {Role} from Level {Lvl}", roleId, level);
            Save();
            return true;
        }
        return false;
    }

    // ── Log Channels ───────────────────────────────────────────────────────

    public Dictionary<string, ulong> GetLogChannels() => _data.LogChannels;

    public void SetLogChannel(string eventType, ulong channelId)
    {
        _data.LogChannels[eventType] = channelId;
        _logger.LogInformation("Log channel for {Event} set to {Channel}", eventType, channelId);
        Save();
    }

    public void ClearLogChannel(string eventType)
    {
        if (_data.LogChannels.Remove(eventType))
        {
            _logger.LogInformation("Cleared log channel for {Event}", eventType);
            Save();
        }
    }

    // ── Guild Verification Config ──────────────────────────────────────────

    public GuildVerificationConfig GetOrCreateGuildConfig(ulong guildId)
    {
        if (!_data.GuildConfigs.TryGetValue(guildId, out var cfg))
        {
            cfg = new GuildVerificationConfig();
            _data.GuildConfigs[guildId] = cfg;
            _logger.LogInformation("Created default verification config for guild {GuildId}", guildId);
            Save();
        }
        return cfg;
    }

    public GuildVerificationConfig? GetGuildConfig(ulong guildId)
        => _data.GuildConfigs.TryGetValue(guildId, out var cfg) ? cfg : null;

    public IReadOnlyDictionary<ulong, GuildVerificationConfig> GetAllGuildConfigs()
        => _data.GuildConfigs;


    public void SaveGuildConfig(ulong guildId, GuildVerificationConfig cfg)
    {
        _data.GuildConfigs[guildId] = cfg;
        _logger.LogInformation("Saved verification config for guild {GuildId}", guildId);
        Save();
    }

    // ── Verified Members ──────────────────────────────────────────────────

    public bool IsVerified(ulong guildId, ulong memberId)
    {
        return _data.VerifiedMembers.TryGetValue(guildId, out var set)
               && set.Contains(memberId);
    }

    public void MarkVerified(ulong guildId, ulong memberId)
    {
        if (!_data.VerifiedMembers.TryGetValue(guildId, out var set))
        {
            set = new List<ulong>();
            _data.VerifiedMembers[guildId] = set;
        }
        if (!set.Contains(memberId))
        {
            set.Add(memberId);
            _logger.LogInformation("Member {MemberId} marked as verified in guild {GuildId}", memberId, guildId);
            Save();
        }
    }

    public void UnmarkVerified(ulong guildId, ulong memberId)
    {
        if (_data.VerifiedMembers.TryGetValue(guildId, out var set) && set.Remove(memberId))
        {
            _logger.LogInformation("Member {MemberId} un-verified in guild {GuildId}", memberId, guildId);
            Save();
        }
    }

    public IReadOnlyList<ulong> GetVerifiedMembers(ulong guildId)
        => _data.VerifiedMembers.TryGetValue(guildId, out var set)
            ? set.AsReadOnly()
            : Array.Empty<ulong>();

    // ── Persistence ────────────────────────────────────────────────────────

    private static bool EnsureDefaults(BotData data)
    {
        var changed = false;

        data.Perms         ??= new PermissionConfig();
        data.LogChannels   ??= new Dictionary<string, ulong>();
        data.GuildConfigs  ??= new Dictionary<ulong, GuildVerificationConfig>();
        data.VerifiedMembers ??= new Dictionary<ulong, List<ulong>>();

        if (data.Perms.LevelOrder == null)
        {
            data.Perms.LevelOrder = new List<string> { "Moderator", "Admin" };
            changed = true;
        }

        data.Perms.LevelRoles   ??= new Dictionary<string, List<ulong>>();
        data.Perms.CommandLevels ??= new Dictionary<string, string>();

        foreach (var level in data.Perms.LevelOrder)
        {
            if (!data.Perms.LevelRoles.ContainsKey(level))
            {
                data.Perms.LevelRoles[level] = new List<ulong>();
                changed = true;
            }
        }

        // Merge in any new default commands that don't yet exist in the persisted file
        var defaultCommands = new PermissionConfig().CommandLevels;
        foreach (var (command, level) in defaultCommands)
        {
            if (!data.Perms.CommandLevels.ContainsKey(command))
            {
                data.Perms.CommandLevels[command] = level;
                changed = true;
            }
        }

        return changed;
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_data, _jsonOptions);
            File.WriteAllText(_dataPath, json);
            _logger.LogDebug("Saved data.json");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save data.json");
        }
    }
}
