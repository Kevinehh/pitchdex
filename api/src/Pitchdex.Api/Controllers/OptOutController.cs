using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pitchdex.Application.Outreach;

namespace Pitchdex.Api.Controllers;

/// <summary>
/// The opt-out link at the bottom of every campaign email, for investors rather than founders:
/// no sign-in, and a plain page rather than the web app. Opening the link asks; the button posts
/// back to the same address and opts out. The same POST also works as a one-click unsubscribe
/// (RFC 8058) if mail clients are given the link.
/// </summary>
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("api/u/{token}")]
public sealed class OptOutController(OptOutHandler handler) : ControllerBase
{
    [HttpGet]
    public async Task<ContentResult> Ask(string token, CancellationToken ct)
    {
        var state = await handler.PreviewAsync(token, ct);
        return state switch
        {
            null => Page(OptOutPages.NotFound(), StatusCodes.Status404NotFound),
            { OptedOut: true } => Page(OptOutPages.Done(state.Email)),
            _ => Page(OptOutPages.Ask(state.Email)),
        };
    }

    [HttpPost]
    public async Task<ContentResult> Confirm(string token, CancellationToken ct)
    {
        var state = await handler.ConfirmAsync(token, ct);
        return state is null
            ? Page(OptOutPages.NotFound(), StatusCodes.Status404NotFound)
            : Page(OptOutPages.Done(state.Email));
    }

    private ContentResult Page(string html, int status = StatusCodes.Status200OK)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Robots-Tag"] = "noindex";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return new ContentResult { Content = html, ContentType = "text/html; charset=utf-8", StatusCode = status };
    }
}

/// <summary>The opt-out pages: small, self-contained HTML that reads well on a phone.</summary>
internal static class OptOutPages
{
    public static string Ask(string email) => Layout(
        "Unsubscribe?",
        $"""
        <h1>Unsubscribe?</h1>
        <p><strong>{Encode(email)}</strong> won't get any more emails sent through Pitchdex, from this founder or anyone else.</p>
        <form method="post">
          <button type="submit">Unsubscribe</button>
        </form>
        """);

    public static string Done(string email) => Layout(
        "You're unsubscribed",
        $"""
        <h1>You're unsubscribed</h1>
        <p><strong>{Encode(email)}</strong> won't get any more emails sent through Pitchdex. Sorry for the bother.</p>
        """);

    public static string NotFound() => Layout(
        "Link not recognized",
        """
        <h1>This link doesn't work</h1>
        <p>It may have been cut short when it was copied. Try the link in the email again, or reply to the email and ask not to be contacted.</p>
        """);

    private static string Encode(string text) => HtmlEncoder.Default.Encode(text);

    private static string Layout(string title, string body) =>
        $$"""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <meta name="robots" content="noindex">
          <title>{{title}} · Pitchdex</title>
          <style>
            :root { color-scheme: light dark; --fg: #18181b; --muted: #52525b; --bg: #fafafa; --card: #fff; --line: #e4e4e7; --accent: #18181b; --on-accent: #fff; }
            @media (prefers-color-scheme: dark) {
              :root { --fg: #fafafa; --muted: #a1a1aa; --bg: #09090b; --card: #18181b; --line: #27272a; --accent: #fafafa; --on-accent: #18181b; }
            }
            body { margin: 0; min-height: 100vh; display: grid; place-items: center; padding: 16px; box-sizing: border-box;
              background: var(--bg); color: var(--fg); font: 16px/1.6 system-ui, -apple-system, "Segoe UI", sans-serif; }
            main { width: 100%; max-width: 28rem; background: var(--card); border: 1px solid var(--line); border-radius: 12px; padding: 28px; box-sizing: border-box; }
            h1 { margin: 0 0 8px; font-size: 1.25rem; line-height: 1.3; }
            p { margin: 0 0 20px; color: var(--muted); overflow-wrap: anywhere; }
            p:last-child { margin-bottom: 0; }
            strong { color: var(--fg); font-weight: 600; }
            button { font: inherit; font-weight: 600; padding: 10px 18px; border: 0; border-radius: 8px; background: var(--accent); color: var(--on-accent); cursor: pointer; }
            button:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
          </style>
        </head>
        <body>
          <main>
        {{body}}
          </main>
        </body>
        </html>
        """;
}
