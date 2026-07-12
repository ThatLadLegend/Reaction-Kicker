using Disqord;
using Disqord.Bot;
using Disqord.Bot.Commands;
using Disqord.Gateway;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qmmands;
using ZodiacBot.Services;

namespace ZodiacBot;

/// <summary>
/// Hooks Ready, OnAfterExecuted (preferred over OnCommandResult — fires even when
/// a command doesn't explicitly call Response()), and OnFailedResult.
/// </summary>
public class ZodiacBot : DiscordBot
{
    private readonly LoggingService _logging;
    private readonly DataService    _data;
    private readonly DiscordClient  _client;

    public ZodiacBot(
        IOptions<DiscordBotConfiguration> options,
        ILogger<ZodiacBot>                logger,
        IServiceProvider                  services,
        DiscordClient                     client,
        DataService                       data,
        LoggingService                    logging)
        : base(options, logger, services, client)
    {
        _client  = client;
        _data    = data;
        _logging = logging;

        Ready += OnBotReady;
    }

    private Task OnBotReady(object? sender, ReadyEventArgs e)
    {
        Logger.LogInformation("Bot Engine: {BotName} is online. Log Targets: {Count}",
            _client.CurrentUser.Tag,
            _data.GetLogChannels().Count);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Called post-execution, before OnCommandResult/OnFailedResult.
    /// Unlike OnCommandResult, this fires even when the command never called Response().
    /// Returning true lets the normal result handlers run afterward.
    /// </summary>
    protected override async ValueTask<bool> OnAfterExecuted(IDiscordCommandContext context, IResult result)
    {
        Logger.LogInformation("/{Command} executed by {User} ({UserId})",
            context.Command?.Name ?? "unknown",
            context.Author?.Tag   ?? "unknown",
            context.Author?.Id);

        await _logging.LogCommandExecutionAsync(context);
        return true; // allow OnCommandResult / OnFailedResult to run as normal
    }

    protected override async ValueTask OnFailedResult(IDiscordCommandContext context, IResult result)
    {
        if (result is ExceptionResult exResult)
        {
            Logger.LogError(exResult.Exception, "Unhandled exception in command '{Command}'",
                context.Command?.Name ?? "unknown");

            await _logging.LogAsync(this, "error",
                LoggingService.BuildEmbed("Command Error",
                    $"An unhandled exception occurred in `{context.Command?.Name ?? "unknown"}`.", Color.Red)
                    .AddField("User",    context.Author.Mention,     true)
                    .AddField("Channel", $"<#{context.ChannelId}>",  true)
                    .AddField("Error",   exResult.Exception.Message, false));
        }
        await base.OnFailedResult(context, result);
    }
}
