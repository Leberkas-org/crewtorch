using System.Net;
using Crewtorch.Protocol;

namespace Crewtorch.Server;

/// <summary>What somebody sees who opens the server in a browser.</summary>
static class Pages
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/", () => Page("Crewtorch", "This server keeps co-op saves for a crew. Use it with the Crewtorch app."));
        app.MapGet("/invite", () => Page("You are invited", "Copy the address of this page and paste it into the Crewtorch app."));
    }

    static IResult Page(string title, string text)
    {
        var source = SourceLink.Of(typeof(Pages).Assembly) is { } link
            ? $"<p><a href='{WebUtility.HtmlEncode(link.ToString())}'>Source code</a> (AGPL-3.0)</p>" : "";
        return Results.Text("<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width'><title>Crewtorch</title>"
            + $"<body style='font:18px system-ui;max-width:32em;margin:15vh auto;padding:0 1em'><h1>{title}</h1><p>{text}</p>{source}", "text/html");
    }
}
