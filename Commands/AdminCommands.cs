using Disqord;
using Disqord.Bot.Commands;
using Disqord.Bot.Commands.Application;
using Qmmands;
using ZodiacBot.Services;

namespace ZodiacBot.Commands;

/// <summary>/admin — permission and log administration.</summary>
[SlashGroup("admin")]
public class AdminCommands : DiscordApplicationGuildModuleBase
{
    // ── Levels ─────────────────────────────────────────────────────────────

    [SlashGroup("levels")]
    public class LevelsSubGroup : DiscordApplicationGuildModuleBase
    {
        private readonly DataService    _data;
        private readonly LoggingService _logging;

        public LevelsSubGroup(DataService data, LoggingService logging)
        {
            _data    = data;
            _logging = logging;
        }

        [SlashCommand("add")]
        [Description("Add a new permission level.")]
        public IResult LevelsAdd(
            [Description("Name of the new level.")] string name)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (_data.GetPermConfig().LevelOrder.Contains(name))
                return Response(CommandHelper.Ephemeral($"Level `{name}` already exists."));

            _data.AddLevel(name);
            _ = _logging.LogAsync(Bot, "admin.levels.updated",
                LoggingService.BuildEmbed("Permission Level Added", $"Level **{name}** was added.", Color.Green)
                    .AddField("Added By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral(
                $"Level **{name}** added at position {_data.GetPermConfig().LevelOrder.Count}."));
        }

        [SlashCommand("remove")]
        [Description("Remove a permission level.")]
        public IResult LevelsRemove(
            [Description("Name of the level to remove.")] string name)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var referencedBy = _data.GetPermConfig().CommandLevels
                .Where(kv => kv.Value == name).Select(kv => kv.Key).ToList();
            if (referencedBy.Any())
                return Response(CommandHelper.Ephemeral(
                    $"Cannot remove level `{name}` — still assigned to: `{string.Join("`, `", referencedBy)}`.\n" +
                    "Update those commands first with `/admin perms set`."));

            if (!_data.RemoveLevel(name))
                return Response(CommandHelper.Ephemeral($"Level `{name}` not found."));

            _ = _logging.LogAsync(Bot, "admin.levels.updated",
                LoggingService.BuildEmbed("Permission Level Removed", $"Level **{name}** was removed.", Color.Orange)
                    .AddField("Removed By", Context.Author.Mention, true));
            return Response(CommandHelper.Ephemeral($"Level **{name}** removed."));
        }

        [AutoComplete("remove")]
        public void AutoCompleteLevelsRemove(AutoComplete<string> name)
        {
            if (name.IsFocused)
                name.Choices.AddRange(_data.GetPermConfig().LevelOrder);
        }

        [SlashCommand("list")]
        [Description("List permission levels and their roles.")]
        public IResult LevelsList()
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var perms = _data.GetPermConfig();
            if (!perms.LevelOrder.Any())
                return Response(CommandHelper.Ephemeral("No permission levels configured."));

            var embed = new LocalEmbed()
                .WithTitle("Permission Levels")
                .WithColor(new Color(0x5865F2))
                .WithTimestamp(DateTimeOffset.UtcNow);

            for (int i = 0; i < perms.LevelOrder.Count; i++)
            {
                var level = perms.LevelOrder[i];
                var roles = perms.LevelRoles.TryGetValue(level, out var r) && r.Any()
                    ? string.Join(", ", r.Select(id => $"<@&{id}>"))
                    : "*(no roles)*";
                embed.AddField($"{i + 1}. {level}", roles);
            }

            return Response(CommandHelper.EphemeralEmbed(embed));
        }
    }

    // ── Perms ──────────────────────────────────────────────────────────────

    [SlashGroup("perms")]
    public class PermsSubGroup : DiscordApplicationGuildModuleBase
    {
        private readonly DataService    _data;
        private readonly LoggingService _logging;

        public PermsSubGroup(DataService data, LoggingService logging)
        {
            _data    = data;
            _logging = logging;
        }

        [SlashCommand("set")]
        [Description("Set the required level for a command.")]
        public IResult PermsSet(
            [Description("Command ID to modify.")]                    string command,
            [Description("Level to require, or leave blank for none.")] string level = "")
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var perms = _data.GetPermConfig();
            if (!perms.CommandLevels.ContainsKey(command))
                return Response(CommandHelper.Ephemeral($"Command `{command}` not found."));

            if (!string.IsNullOrEmpty(level) && !perms.LevelOrder.Contains(level))
                return Response(CommandHelper.Ephemeral(
                    $"Level `{level}` not found. Known levels: {string.Join(", ", perms.LevelOrder)}."));

            _data.SetCommandLevel(command, level);
            var levelDisplay = string.IsNullOrEmpty(level) ? "*(anyone)*" : $"**{level}**";

            _ = _logging.LogAsync(Bot, "admin.perms.updated",
                LoggingService.BuildEmbed("Command Permission Updated",
                    $"Command `{command}` permission was updated.", Color.Blue)
                    .AddField("Required Level", string.IsNullOrEmpty(level) ? "Anyone" : level, true)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"Command `{command}` now requires {levelDisplay}."));
        }

        [AutoComplete("set")]
        public void AutoCompletePermsSet(AutoComplete<string> command, AutoComplete<string> level)
        {
            if (command.IsFocused)
            {
                var input = command.RawArgument?.ToLower() ?? "";
                command.Choices.AddRange(_data.GetPermConfig().CommandLevels.Keys
                    .Where(x => string.IsNullOrEmpty(input) || x.ToLower().Contains(input))
                    .Take(25));
            }
            if (level.IsFocused)
            {
                var input = level.RawArgument?.ToLower() ?? "";
                level.Choices.AddRange(_data.GetPermConfig().LevelOrder
                    .Where(x => string.IsNullOrEmpty(input) || x.ToLower().Contains(input))
                    .Take(25));
            }
        }

        [SlashCommand("add-role")]
        [Description("Add a Discord role to a permission level.")]
        public IResult PermsAddRole(
            [Description("The level to add the role to.")] string level,
            [Description("The Discord role to add.")]      IRole  role)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (!_data.GetPermConfig().LevelOrder.Contains(level))
                return Response(CommandHelper.Ephemeral($"Level `{level}` not found."));

            if (!_data.AddLevelRole(level, role.Id))
                return Response(CommandHelper.Ephemeral($"Could not add role to level `{level}`."));

            _ = _logging.LogAsync(Bot, "admin.perms.updated",
                LoggingService.BuildEmbed("Permission Role Added",
                    $"{role.Mention} was added to **{level}**.", Color.Green)
                    .AddField("Updated By", Context.Author.Mention, true));
            return Response(CommandHelper.Ephemeral($"Added {role.Mention} to level **{level}**."));
        }

        [AutoComplete("add-role")]
        public void AutoCompleteAddRole(AutoComplete<string> level)
        {
            if (level.IsFocused)
                level.Choices.AddRange(_data.GetPermConfig().LevelOrder);
        }

        [SlashCommand("remove-role")]
        [Description("Remove a Discord role from a permission level.")]
        public IResult PermsRemoveRole(
            [Description("The level to remove the role from.")] string level,
            [Description("The Discord role to remove.")]        IRole  role)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (!_data.RemoveLevelRole(level, role.Id))
                return Response(CommandHelper.Ephemeral(
                    $"Role {role.Mention} is not assigned to level `{level}`, or level doesn't exist."));

            _ = _logging.LogAsync(Bot, "admin.perms.updated",
                LoggingService.BuildEmbed("Permission Role Removed",
                    $"{role.Mention} was removed from **{level}**.", Color.Orange)
                    .AddField("Updated By", Context.Author.Mention, true));
            return Response(CommandHelper.Ephemeral($"Removed {role.Mention} from level **{level}**."));
        }

        [AutoComplete("remove-role")]
        public void AutoCompleteRemoveRole(AutoComplete<string> level)
        {
            if (level.IsFocused)
                level.Choices.AddRange(_data.GetPermConfig().LevelOrder);
        }
    }

    // ── Logs ───────────────────────────────────────────────────────────────

    [SlashGroup("logs")]
    public class LogsSubGroup : DiscordApplicationGuildModuleBase
    {
        private readonly DataService    _data;
        private readonly LoggingService _logging;

        public LogsSubGroup(DataService data, LoggingService logging)
        {
            _data    = data;
            _logging = logging;
        }

        [SlashCommand("set")]
        [Description("Set a log channel for an event type.")]
        public IResult LogsSet(
            [Description("The event type to route.")]          string   eventType,
            [Description("The channel to send logs to.")]      IChannel channel)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var normalised = LoggingService.AvailableEventTypes
                .FirstOrDefault(x => x.Equals(eventType, StringComparison.OrdinalIgnoreCase));
            if (normalised == null)
                return Response(CommandHelper.Ephemeral(
                    $"Unknown log event `{eventType}`. Choose one of: {string.Join(", ", LoggingService.AvailableEventTypes)}."));

            _data.SetLogChannel(normalised, channel.Id);
            _ = _logging.LogAsync(Bot, "admin.logs.updated",
                LoggingService.BuildEmbed("Log Channel Updated",
                    $"Log event **{normalised}** now routes to <#{channel.Id}>.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));
            return Response(CommandHelper.Ephemeral(
                $"Logs for **{normalised}** will now be sent to <#{channel.Id}>."));
        }

        [SlashCommand("clear")]
        [Description("Clear the log channel for an event type.")]
        public IResult LogsClear(
            [Description("The event type to clear.")] string eventType)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var normalised = LoggingService.AvailableEventTypes
                .FirstOrDefault(x => x.Equals(eventType, StringComparison.OrdinalIgnoreCase));
            if (normalised == null)
                return Response(CommandHelper.Ephemeral(
                    $"Unknown log event `{eventType}`. Choose one of: {string.Join(", ", LoggingService.AvailableEventTypes)}."));

            _data.ClearLogChannel(normalised);
            _ = _logging.LogAsync(Bot, "admin.logs.updated",
                LoggingService.BuildEmbed("Log Channel Cleared",
                    $"Log routing for **{normalised}** was cleared.", Color.Orange)
                    .AddField("Updated By", Context.Author.Mention, true));
            return Response(CommandHelper.Ephemeral($"Cleared log channel for **{normalised}**."));
        }

        [SlashCommand("list")]
        [Description("Show all configured log channels.")]
        public IResult LogsList()
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var channels = _data.GetLogChannels();
            if (!channels.Any())
                return Response(CommandHelper.Ephemeral("No log channels configured."));

            var embed = new LocalEmbed()
                .WithTitle("Log Channels")
                .WithColor(Color.Teal)
                .WithTimestamp(DateTimeOffset.UtcNow);

            foreach (var (eventType, channelId) in channels.OrderBy(kv => kv.Key))
                embed.AddField(eventType, $"<#{channelId}>", true);

            return Response(CommandHelper.EphemeralEmbed(embed));
        }

        [AutoComplete("set")]
        public void AutoCompleteLogSet(AutoComplete<string> eventType)
        {
            if (!eventType.IsFocused) return;
            eventType.Choices.AddRange(LoggingService.AvailableEventTypes);
        }

        [AutoComplete("clear")]
        public void AutoCompleteLogClear(AutoComplete<string> eventType)
        {
            if (!eventType.IsFocused) return;
            eventType.Choices.AddRange(LoggingService.AvailableEventTypes);
        }
    }
}
