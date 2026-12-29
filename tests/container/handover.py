"""Hands a random 30 MB save back and forth between two players through the running container.

Usage: python tests/container/handover.py <compose project> <port>
Steam cannot be scripted, so the script stores the two signed-in devices in the database itself.
"""
import concurrent.futures, hashlib, json, os, random, subprocess, sys, time, urllib.request, uuid

project, port = sys.argv[1:]
BASE, CHUNK = f"http://127.0.0.1:{port}", 4 * 1024 * 1024
sha = lambda data: hashlib.sha256(data).hexdigest()
new = lambda: str(uuid.uuid4())


class Player:
    def __init__(self, steam_id):
        self.id, self.token = steam_id, os.urandom(32).hex()
        script = f"""db.getSiblingDB('crewtorch').devices.insertOne({{_id: UUID('{new()}'), SteamId: '{steam_id}',
            TokenHash: '{sha(self.token.encode())}', Name: 'script', CreatedAt: new Date(), LastUsedAt: new Date()}})"""
        subprocess.run(["docker", "compose", "-p", project, "exec", "-T", "db", "mongosh", "--quiet", "--eval", script], check=True, capture_output=True)

    def call(self, method, path, body=None, raw=False):
        data = body if isinstance(body, bytes) or body is None else json.dumps(body).encode()
        headers = {"Authorization": "Bearer " + self.token, "X-Crewtorch-Version": "1.0.0",
                   "Content-Type": "application/octet-stream" if isinstance(body, bytes) else "application/json"}
        with urllib.request.urlopen(urllib.request.Request(BASE + path, data, headers, method=method), timeout=60) as answer:
            content = answer.read()
        return content if raw else json.loads(content) if content else None

    def upload(self, group, data, based_on=None):
        chunks = {sha(part): part for part in (data[i:i + CHUNK] for i in range(0, len(data), CHUNK))}
        order = [sha(data[i:i + CHUNK]) for i in range(0, len(data), CHUNK)]
        missing = self.call("POST", f"{group}/chunks/missing", {"hashes": order})["hashes"]
        with concurrent.futures.ThreadPoolExecutor(3) as pool:
            list(pool.map(lambda h: self.call("PUT", f"{group}/chunks/{h}", chunks[h]), missing))
        return {"id": new(), "runId": new(), "gameBuild": "1", "basedOn": based_on,
                "files": [{"path": "valley.save", "size": len(data), "sha256": sha(data), "chunks": order}]}, len(missing)

    def download(self, group, version):
        file = version["files"][0]
        with concurrent.futures.ThreadPoolExecutor(3) as pool:
            data = b"".join(pool.map(lambda h: self.call("GET", f"{group}/chunks/{h}", raw=True), file["chunks"]))
        assert sha(data) == file["sha256"], "The hash is wrong."
        return data


anna, ben = Player("76561198000000001"), Player("76561198000000002")
group = "/v1/groups/" + anna.call("POST", "/v1/groups", {"name": "Test"})["id"]
anna.call("POST", f"{group}/members", {"steamId": ben.id})
save = bytearray(os.urandom(30 * 1024 * 1024))
version, _ = anna.upload(group, bytes(save))
world = f"{group}/worlds/" + anna.call("POST", f"{group}/worlds", {
    "requestId": new(), "worldId": new(), "name": "Valley", "game": "dirt-town", "version": version})["id"]

for turn in range(10):
    player, started = (anna, ben)[turn % 2], time.monotonic()
    session = player.call("POST", f"{world}/host", {"requestId": new(), "newSessionId": new()})
    history = player.call("GET", f"{world}/versions")
    assert history[0]["id"] == session["headId"]
    got = player.download(group, history[0])
    assert got == bytes(save), "The save is not the one the other player left."
    at = random.randrange(len(save) - 1000)
    save[at:at + 1000] = os.urandom(1000)
    version, sent = player.upload(group, bytes(save), session["headId"])
    player.call("POST", f"{world}/runs", {"requestId": new(), "sessionId": session["sessionId"], "version": version})
    player.call("POST", f"{world}/hand-back", {"requestId": new(), "sessionId": session["sessionId"], "lastVersionId": version["id"]})
    print(f"handover {turn + 1}: identical, {sent} of {len(version['files'][0]['chunks'])} parts sent, {time.monotonic() - started:.1f} s")
print("OK")
