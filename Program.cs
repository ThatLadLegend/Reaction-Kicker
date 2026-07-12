using Disqord;
using Disqord.Bot;
using Disqord.Bot.Hosting;
using Disqord.Gateway;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZodiacBot;
using ZodiacBot.Services;

var clientID = string.Empty;
EnsureConfigFile();

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureAppConfiguration((_, cfg) => cfg
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("config.json", optional: false, reloadOnChange: false))
    .UseSerilog((context, _, config) =>
    {
        config.ReadFrom.Configuration(context.Configuration);
        config.Filter.ByExcluding(x =>
        {
            var msg = x.RenderMessage();
            return msg.Contains("Heartbeat",       StringComparison.OrdinalIgnoreCase)
                || msg.Contains("PRESENCE_UPDATE", StringComparison.OrdinalIgnoreCase) 
                || msg.Contains("MESSAGE_UPDATE", StringComparison.OrdinalIgnoreCase) 
                || msg.Contains("Cached bucket hash", StringComparison.OrdinalIgnoreCase) 
                || msg.Contains("Updated the bucket", StringComparison.OrdinalIgnoreCase) 
                || msg.Contains("INTERACTION_CREATE", StringComparison.OrdinalIgnoreCase);
        });
    })
    .ConfigureDiscordBot<ZodiacBot.ZodiacBot>((ctx, bot) =>
    {
        bot.Token    = ctx.Configuration["Token"]!;
        clientID     = ctx.Configuration["ClientId"];
        bot.Intents  = GatewayIntents.LibraryRecommended | GatewayIntents.Members;

        bot.Activities = new List<LocalActivity>
        {
            new(ctx.Configuration["Status:Status"]!, Enum.Parse<ActivityType>(ctx.Configuration["Status:ActivityType"]!))
        };

        bot.ServiceAssemblies = [typeof(Program).Assembly];
    })
    .ConfigureServices((_, services) =>
    {
        services.AddSingleton<DataService>();
        services.AddSingleton<LoggingService>();
        // Disqord auto-discovers and hosts DiscordBotService subclasses in ServiceAssemblies;
        // AddSingleton is still needed to wire DI constructor injection.
        services.AddSingleton<VerificationService>();
    })
    .UseDefaultServiceProvider(x =>
    {
        x.ValidateScopes  = true;
        x.ValidateOnBuild = true;
    })
    .UseConsoleLifetime();

using var host = builder.Build();

_ = Task.Run(() =>
{
    var logger = host.Services.GetRequiredService<ILogger<Program>>();
    try
    {
        if (!string.IsNullOrEmpty(clientID))
        {
            logger.LogInformation(
                "Invite me using the Link: https://discord.com/api/oauth2/authorize?client_id={ClientId}&permissions=6756501368859862&scope=applications.commands%20bot",
                clientID);
        }
        else
        {
            logger.LogWarning("ClientId is not set in configuration, cannot generate invite link.");
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Startup log task failed.");
    }
});

await host.RunAsync();

// ── Config bootstrap ───────────────────────────────────────────────────────

static void EnsureConfigFile()
{
    var configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
    JsonObject root;

    if (File.Exists(configPath))
    {
        try
        {
            root = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject ?? new JsonObject();
        }
        catch
        {
            root = new JsonObject();
        }
    }
    else
    {
        root = new JsonObject();
    }

    var changed = false;

    changed |= EnsureString(root, "Token",    string.Empty);
    changed |= EnsureString(root, "ClientId", string.Empty);
    changed |= EnsureStatus(root);
    changed |= EnsureSerilog(root);

    if (changed || !File.Exists(configPath))
    {
        File.WriteAllText(configPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}

static bool EnsureStatus(JsonObject root)
{
    var changed = false;
    if (root["Status"] is not JsonObject status)
    {
        status = new JsonObject();
        root["Status"] = status;
        changed = true;
    }
    changed |= EnsureString(status, "Status",       "Watching for unverified members");
    changed |= EnsureString(status, "ActivityType", "Watching");
    return changed;
}

static bool EnsureSerilog(JsonObject root)
{
    if (root["Serilog"] is JsonObject) return false;

    root["Serilog"] = JsonNode.Parse("""
{
  "MinimumLevel": {
    "Default": "Verbose",
    "Override": {
      "Microsoft.EntityFrameworkCore": "Warning"
    }
  },
  "WriteTo": [
    {
      "Name": "Console",
      "Args": {
        "outputTemplate": "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"
      }
    },
    {
      "Name": "File",
      "Args": {
        "path": "logs/log.txt",
        "rollingInterval": "Day"
      }
    }
  ]
}
""");

    return true;
}

static bool EnsureString(JsonObject root, string key, string defaultValue)
{
    if (root[key] is JsonValue value && value.TryGetValue<string>(out _))
        return false;

    root[key] = defaultValue;
    return true;
}
