using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Crewtorch.Core;
using Crewtorch.Protocol;

namespace Crewtorch.Client.Server;

/// <summary>The server understood the request and said no.</summary>
public sealed class RefusedException(Problem problem) : Exception(problem.Title)
{
    public Problem Problem => problem;
    public bool Is(string code) => problem.Code == code;
}

/// <summary>There was no usable answer. The same request can be sent again.</summary>
public sealed class ServerUnreachableException(Sentence sentence, Exception? inner = null) : Exception(sentence.ToString(), inner)
{
    public Sentence Sentence => sentence;
}

/// <summary>One server, one signed-in device.</summary>
public sealed class ServerApi : IDisposable
{
    public static string AppVersion { get; } = typeof(ServerApi).Assembly.GetName().Version!.ToString(3);

    readonly HttpClient http;

    public ServerApi(Uri server, string? token, HttpMessageHandler? handler = null)
    {
        Server = server;
        Token = token;
        http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
        {
            BaseAddress = server,
            Timeout = TimeSpan.FromSeconds(100),
        };
        http.DefaultRequestHeaders.Add("X-Crewtorch-Version", AppVersion);
        if (token is not null) http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    }

    public Uri Server { get; }
    public string? Token { get; }

    public void Dispose() => http.Dispose();

    public Task<ServerInfo> Info(CancellationToken stop = default) => Get("/v1/server", ProtocolJson.Default.ServerInfo, stop);
    public Task<SignedIn> Exchange(ExchangeCode code, CancellationToken stop = default) =>
        Post("/v1/auth/token", code, ProtocolJson.Default.ExchangeCode, ProtocolJson.Default.SignedIn, stop);

    public Task<Me> Me(CancellationToken stop = default) => Get("/v1/me", ProtocolJson.Default.Me, stop);
    public Task<Me> SetName(string name, CancellationToken stop = default) =>
        Send(HttpMethod.Put, "/v1/me", new SetDisplayName(name), ProtocolJson.Default.SetDisplayName, ProtocolJson.Default.Me, stop);
    public Task<ImmutableList<Device>> Devices(CancellationToken stop = default) => Get("/v1/devices", ProtocolJson.Default.ImmutableListDevice, stop);
    public Task RemoveDevice(Guid id, CancellationToken stop = default) => Delete($"/v1/devices/{id}", stop);

    public Task<ImmutableList<Group>> Groups(CancellationToken stop = default) => Get("/v1/groups", ProtocolJson.Default.ImmutableListGroup, stop);
    public Task<Group> CreateGroup(string name, CancellationToken stop = default) =>
        Post("/v1/groups", new CreateGroup(name), ProtocolJson.Default.CreateGroup, ProtocolJson.Default.Group, stop);
    public Task<Group> RenameGroup(Guid group, string name, CancellationToken stop = default) =>
        Send(HttpMethod.Put, $"/v1/groups/{group}", new CreateGroup(name), ProtocolJson.Default.CreateGroup, ProtocolJson.Default.Group, stop);
    public Task<Group> AddMember(Guid group, string steamId, CancellationToken stop = default) =>
        Post($"/v1/groups/{group}/members", new AddMember(steamId), ProtocolJson.Default.AddMember, ProtocolJson.Default.Group, stop);
    public Task<Group> SetRole(Guid group, string steamId, bool isAdmin, CancellationToken stop = default) =>
        Send(HttpMethod.Put, $"/v1/groups/{group}/members/{Uri.EscapeDataString(steamId)}", new SetRole(isAdmin),
            ProtocolJson.Default.SetRole, ProtocolJson.Default.Group, stop);
    public Task RemoveMember(Guid group, string steamId, CancellationToken stop = default) =>
        Delete($"/v1/groups/{group}/members/{Uri.EscapeDataString(steamId)}", stop);
    public async Task<Invite> Invite(Guid group, CancellationToken stop = default) =>
        await Read(await Raw(HttpMethod.Post, $"/v1/groups/{group}/invites", null, stop), ProtocolJson.Default.Invite, stop);
    public Task<Group> UseInvite(string code, CancellationToken stop = default) =>
        Post("/v1/invites/use", new UseInvite(code), ProtocolJson.Default.UseInvite, ProtocolJson.Default.Group, stop);

    public Task<ImmutableList<World>> Worlds(Guid group, CancellationToken stop = default) =>
        Get($"/v1/groups/{group}/worlds", ProtocolJson.Default.ImmutableListWorld, stop);
    public Task<World> AddWorld(Guid group, AddWorld world, CancellationToken stop = default) =>
        Post($"/v1/groups/{group}/worlds", world, ProtocolJson.Default.AddWorld, ProtocolJson.Default.World, stop);
    public Task<World> Rename(Guid group, Guid world, string name, CancellationToken stop = default) =>
        Send(HttpMethod.Put, Url(group, world), new RenameWorld(name), ProtocolJson.Default.RenameWorld, ProtocolJson.Default.World, stop);
    public Task DeleteWorld(Guid group, Guid world, CancellationToken stop = default) => Delete(Url(group, world), stop);
    public Task<ImmutableList<Protocol.Version>> Versions(Guid group, Guid world, CancellationToken stop = default) =>
        Get(Url(group, world) + "/versions", ProtocolJson.Default.ImmutableListVersion, stop);

    public Task<Done> Host(Guid group, Guid world, TakeHostingRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/host", body, ProtocolJson.Default.TakeHostingRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> TakeOver(Guid group, Guid world, TakeOverRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/take-over", body, ProtocolJson.Default.TakeOverRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> EndSession(Guid group, Guid world, EndSessionRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/end-session", body, ProtocolJson.Default.EndSessionRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> HandBack(Guid group, Guid world, HandBackRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/hand-back", body, ProtocolJson.Default.HandBackRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> CommitRun(Guid group, Guid world, CommitRunRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/runs", body, ProtocolJson.Default.CommitRunRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> CommitSideCopy(Guid group, Guid world, CommitSideCopyRequest body, CancellationToken stop = default) =>
        Post(Url(group, world) + "/side-copies", body, ProtocolJson.Default.CommitSideCopyRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> Push(Guid group, Guid world, Guid version, PushSideCopyRequest body, CancellationToken stop = default) =>
        Post($"{Url(group, world)}/versions/{version}/push", body, ProtocolJson.Default.PushSideCopyRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> Restore(Guid group, Guid world, Guid version, RestoreRequest body, CancellationToken stop = default) =>
        Post($"{Url(group, world)}/versions/{version}/restore", body, ProtocolJson.Default.RestoreRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> SetPinned(Guid group, Guid world, Guid version, SetPinnedRequest body, CancellationToken stop = default) =>
        Post($"{Url(group, world)}/versions/{version}/pin", body, ProtocolJson.Default.SetPinnedRequest, ProtocolJson.Default.Done, stop);
    public Task<Done> DeleteVersion(Guid group, Guid world, Guid version, DeleteVersionRequest body, CancellationToken stop = default) =>
        Post($"{Url(group, world)}/versions/{version}/delete", body, ProtocolJson.Default.DeleteVersionRequest, ProtocolJson.Default.Done, stop);

    public async Task<ImmutableList<string>> MissingChunks(Guid group, ImmutableList<string> hashes, CancellationToken stop) =>
        (await Post($"/v1/groups/{group}/chunks/missing", new FindMissingChunks(hashes),
            ProtocolJson.Default.FindMissingChunks, ProtocolJson.Default.MissingChunks, stop)).Hashes;

    public async Task PutChunk(Guid group, string hash, ReadOnlyMemory<byte> data, CancellationToken stop)
    {
        var body = new ReadOnlyMemoryContent(data);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        (await Raw(HttpMethod.Put, $"/v1/groups/{group}/chunks/{hash}", body, stop)).Dispose();
    }

    public async Task<byte[]> GetChunk(Guid group, string hash, CancellationToken stop)
    {
        using var answer = await Raw(HttpMethod.Get, $"/v1/groups/{group}/chunks/{hash}", null, stop);
        return await answer.Content.ReadAsByteArrayAsync(stop);
    }

    public async Task<byte[]> GetPicture(string hash, CancellationToken stop)
    {
        using var answer = await Raw(HttpMethod.Get, $"/v1/pictures/{hash}", null, stop);
        return await answer.Content.ReadAsByteArrayAsync(stop);
    }

    static string Url(Guid group, Guid world) => $"/v1/groups/{group}/worlds/{world}";

    async Task<T> Get<T>(string url, JsonTypeInfo<T> info, CancellationToken stop) => await Read(await Raw(HttpMethod.Get, url, null, stop), info, stop);

    async Task Delete(string url, CancellationToken stop) => (await Raw(HttpMethod.Delete, url, null, stop)).Dispose();

    Task<TAnswer> Post<T, TAnswer>(string url, T body, JsonTypeInfo<T> info, JsonTypeInfo<TAnswer> answer, CancellationToken stop) =>
        Send(HttpMethod.Post, url, body, info, answer, stop);

    async Task<TAnswer> Send<T, TAnswer>(HttpMethod method, string url, T body, JsonTypeInfo<T> info, JsonTypeInfo<TAnswer> answer, CancellationToken stop)
    {
        var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, info));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return await Read(await Raw(method, url, content, stop), answer, stop);
    }

    static async Task<T> Read<T>(HttpResponseMessage response, JsonTypeInfo<T> info, CancellationToken stop)
    {
        using (response)
        {
            try
            {
                return JsonSerializer.Deserialize(await response.Content.ReadAsByteArrayAsync(stop), info) ?? throw new JsonException();
            }
            catch (JsonException e)
            {
                throw new ServerUnreachableException(new(Say.NotACrewtorchServer), e);
            }
        }
    }

    /// <summary>Everything that is not a clear answer of the server counts as unreachable, so the caller tries again.</summary>
    async Task<HttpResponseMessage> Raw(HttpMethod method, string url, HttpContent? body, CancellationToken stop)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url) { Content = body };
            var response = await http.SendAsync(request, stop);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if (response.Content.Headers.ContentType?.MediaType == "application/problem+json"
                    && JsonSerializer.Deserialize(await response.Content.ReadAsByteArrayAsync(stop), ProtocolJson.Default.Problem) is { } problem
                    && response.StatusCode is not (HttpStatusCode.ServiceUnavailable or HttpStatusCode.InternalServerError or HttpStatusCode.TooManyRequests))
                    throw new RefusedException(problem);
                throw new ServerUnreachableException(new(Say.ServerTrouble), new HttpRequestException(null, null, response.StatusCode));
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            throw new ServerUnreachableException(new(Say.ServerUnreachable), e);
        }
    }
}
