using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Pitchdex.Infrastructure.Investors;
using Pitchdex.Infrastructure.Messaging.Unipile;
using Pitchdex.Infrastructure.Persistence;

namespace Pitchdex.Api.Hosting;

/// <summary>
/// One-off jobs run from the same image as the API, such as
/// <c>dotnet Pitchdex.Api.dll migrate</c>. A deploy runs the migration before it starts any
/// new containers. Each job does its work and exits without starting the web server.
/// </summary>
public static class Commands
{
    /// <summary>
    /// Runs the job the arguments name. False when there's none, only options such as --urls, so
    /// the API starts as usual. Any other word is a mistake: starting the web server instead would
    /// leave a deploy waiting for a job that never ends.
    /// </summary>
    public static async Task<bool> TryRunAsync(string[] args, WebApplication app)
    {
        switch (args)
        {
            case ["migrate"]:
                await MigrateAsync(app);
                return true;
            case ["import-investors", var source]:
                await ImportInvestorsAsync(app, source);
                return true;
            case ["register-webhook", var url]:
                await RegisterWebhookAsync(app, url);
                return true;
            case [var first, ..] when !first.StartsWith('-'):
                throw new ArgumentException(
                    $"Unknown command \"{string.Join(' ', args)}\". Use migrate, import-investors <file>, or register-webhook <url>.");
            default:
                return false;
        }
    }

    private static async Task MigrateAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        app.Logger.LogInformation("Database is up to date");
    }

    /// <param name="source">A file path, or s3://bucket/key.</param>
    private static async Task ImportInvestorsAsync(WebApplication app, string source)
    {
        var downloaded = source.StartsWith("s3://", StringComparison.OrdinalIgnoreCase);
        var path = downloaded ? await DownloadAsync(new Uri(source)) : source;

        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var result = await new InvestorImporter(db).ImportAsync(path, CancellationToken.None);
            app.Logger.LogInformation("Imported investors: {Added} added, {Updated} updated", result.Added, result.Updated);
        }
        finally
        {
            if (downloaded)
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>
    /// Registers Pitchdex's webhook at Unipile for every account, or finds the one already
    /// registered for that address, and prints its signing secret for Messaging:UnipileWebhookSecret.
    /// Run it from a trusted terminal, not as an ECS task: the secret is printed to the console
    /// only, never logged, and a task's console goes to CloudWatch. Uses the Unipile key from
    /// configuration (user secrets or the Messaging__UnipileApiKey variable), never from code.
    /// </summary>
    /// <param name="url">The public address, such as https://www.pitchdex.ai/api/integrations/unipile/webhook.</param>
    private static async Task RegisterWebhookAsync(WebApplication app, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"\"{url}\" isn't an https address. Unipile must reach it from the internet.");
        }

        if (!address.AbsolutePath.TrimEnd('/').Equals(UnipileWebhook.Path, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"The webhook's address must end in {UnipileWebhook.Path}.");
        }

        await using var scope = app.Services.CreateAsyncScope();
        var registration = scope.ServiceProvider.GetService<UnipileWebhookRegistration>()
            ?? throw new InvalidOperationException("Set Messaging:UnipileApiKey first: the webhook is registered with the Unipile key.");

        var endpoint = await registration.RegisterAsync(address, CancellationToken.None);
        Console.WriteLine(endpoint.Created
            ? $"Registered Unipile webhook {endpoint.Id} at {endpoint.Url}."
            : $"Unipile webhook {endpoint.Id} was already registered at {endpoint.Url}; kept it.");

        if (endpoint.MissingEvents.Count > 0)
        {
            Console.WriteLine(
                $"It isn't registered for {string.Join(", ", endpoint.MissingEvents)}. Delete it in Unipile's dashboard and run this again.");
        }

        Console.WriteLine();
        Console.WriteLine("Its signing secret, for Messaging:UnipileWebhookSecret:");
        Console.WriteLine(endpoint.Secret);
    }

    private static async Task<string> DownloadAsync(Uri source)
    {
        using var s3 = new AmazonS3Client();
        using var response = await s3.GetObjectAsync(source.Host, source.AbsolutePath.TrimStart('/'));
        var path = Path.GetTempFileName();
        await using var file = File.Create(path);
        await response.ResponseStream.CopyToAsync(file);
        return path;
    }
}
