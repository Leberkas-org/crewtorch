using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var server = args.ElementAtOrDefault(0) ?? "http://localhost:5199";
var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
var challenge = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));
var port = Random.Shared.Next(49152, 65000);
using var listener = new HttpListener();
listener.Prefixes.Add($"http://127.0.0.1:{port}/");
listener.Start();
Process.Start(new ProcessStartInfo($"{server}/auth/start?challenge={challenge}&port={port}") { UseShellExecute = true });
Console.WriteLine("Sign in through Steam in the browser.");

var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(9));
var code = context.Request.QueryString["code"] ?? "";
context.Response.OutputStream.Write("You are signed in. You can close this page."u8);
context.Response.Close();

using var http = new HttpClient { BaseAddress = new Uri(server) };
var answer = await (await http.PostAsJsonAsync("/auth/token", new { code, secret })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
Console.WriteLine($"SteamID64: {answer.GetProperty("steamId").GetString()}");
var second = await http.PostAsJsonAsync("/auth/token", new { code, secret });
Console.WriteLine($"second use of the code rejected: {second.StatusCode == HttpStatusCode.Unauthorized}");
