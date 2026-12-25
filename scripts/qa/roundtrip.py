"""Exercise the built API and MCP server with real PostgreSQL, no model credentials.

Run from the root after a Release build:
    bash scripts/qa/with-postgres.sh python3 scripts/qa/roundtrip.py
"""
from contextlib import contextmanager
import json
import math
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import threading
import os
from pathlib import Path
import re
import socket
import subprocess as sp
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parents[2]
API = ROOT / "src/Memory.Api/bin/Release/net11.0/Memory.Api.dll"
CLI = ROOT / "src/Memory.Cli/bin/Release/net11.0/memory.dll"
DB = "memory_roundtrip"
HOST = os.environ.get("PGHOST", "")
if not Path(HOST).name.startswith("mem-pg.") or not (Path(HOST) / "data/postmaster.pid").is_file():
    raise SystemExit("Use scripts/qa/with-postgres.sh to supply a disposable cluster.")
if not __debug__:
    raise SystemExit("Assertions must be enabled.")

env = {k: v for k, v in os.environ.items()
       if k in {"HOME", "PATH", "TMPDIR", "DOTNET_ROOT", "DOTNET_PROCESSOR_COUNT", "PLAYWRIGHT_BROWSERS_PATH", "PGPORT", "PGHOST", "PGUSER"}}
env.update(DOTNET_ENVIRONMENT="Testing", ASPNETCORE_ENVIRONMENT="Testing",
           EmbeddingBackfill__Enabled="false", ReflectionSchedule__Enabled="false",
           Logging__LogLevel__Default="Warning", DOTNET_CLI_TELEMETRY_OPTOUT="1")
conn = f"Host={HOST};Port={env['PGPORT']};Database={DB};Username="
admin = conn + "postgres"
runtime = conn + "memory_app"


def run(*cmd, **settings):
    return sp.run(cmd, check=True, env={**env, **settings}, text=True,
                  stdout=sp.PIPE, timeout=60, cwd=ROOT).stdout


def seed(number):
    banner = run("dotnet", CLI, "init", "--org", f"Harbor {number}", "--project", "ferry",
                 "--user-email", f"dispatch{number}@example.org", MEMORY_CONNSTR=admin)
    ids = json.loads(banner[banner.index("{"):])
    key = run("dotnet", CLI, "api-key", "create", "--org", ids["OrganizationId"],
              "--user", ids["UserId"], "--project", ids["ProjectId"], MEMORY_CONNSTR=admin)
    return ids, re.search(r"\bmemk_[\w-]{43}", key).group()


@contextmanager
def serve():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        url = f"http://127.0.0.1:{sock.getsockname()[1]}"
    settings = {**env, "Storage__ConnectionString": runtime, "ASPNETCORE_URLS": url}
    with tempfile.TemporaryFile() as logs, sp.Popen(["dotnet", API], env=settings, cwd=API.parent,
                                                   stdout=logs, stderr=logs) as server:
        try:
            for _ in range(150):
                if server.poll() is not None:
                    raise RuntimeError("API stopped before readiness")
                try:
                    with urlopen(url + "/", timeout=3) as response:
                        assert json.load(response)["recall"] == "/api/recall"
                    break
                except URLError:
                    time.sleep(.2)
            else:
                raise TimeoutError("API readiness")
            yield url
        except Exception:
            logs.seek(0)
            # Only exception types, never headers, keys or provider output.
            print("API diagnostics:", sorted(set(re.findall(rb"\b[\w.]+Exception\b", logs.read()))))
            raise
        finally:
            server.terminate()
            try:
                server.wait(timeout=10)
            except sp.TimeoutExpired:
                server.kill()


def request(url, path, key=None, data=None, status=200, method=None):
    headers = {"Content-Type": "application/json"}
    if key:
        headers["Authorization"] = "Bearer " + key
    body = None if data is None else json.dumps(data).encode()
    message = Request(url + path, data=body, headers=headers, method=method)
    try:
        result = urlopen(message, timeout=15)
    except HTTPError as error:
        result = error
    with result:
        raw = result.read()
        assert result.status == status, (path, result.status, status)
        if raw and result.headers.get_content_type() == "application/json":
            return json.loads(raw), raw
        return None, raw


def rpc(message_id, method, params):
    return {"jsonrpc": "2.0", "id": message_id, "method": method, "params": params}


def mcp(url, key, arguments, name="recall_evidence"):
    headers = {"Authorization": "Bearer " + key, "Content-Type": "application/json",
               "Accept": "application/json, text/event-stream"}

    def send(payload):
        req = Request(url + "/mcp", headers=headers, data=json.dumps(payload).encode())
        with urlopen(req, timeout=20) as res:
            if "Mcp-Session-Id" in res.headers:
                headers["Mcp-Session-Id"] = res.headers["Mcp-Session-Id"]
            if res.status == 202:
                return None
            if res.headers.get_content_type() == "application/json":
                return json.load(res)["result"]
            for line in res:
                if line.startswith(b"data:"):
                    event = json.loads(line[5:])
                    if event.get("id") == payload.get("id"):
                        return event["result"]
            raise AssertionError("MCP reply missing")

    init = send(rpc(1, "initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                      "clientInfo": {"name": "memory-roundtrip", "version": "1"}}))
    headers["MCP-Protocol-Version"] = init["protocolVersion"]
    send({"jsonrpc": "2.0", "method": "notifications/initialized"})
    tools = send(rpc(2, "tools/list", {}))["tools"]
    assert {"recall_evidence", "verify_memory_quote"} <= {tool["name"] for tool in tools}
    result = send(rpc(3, "tools/call", {"name": name, "arguments": arguments}))
    assert not result.get("isError")
    return result["content"][0]["text"].encode()


def browser_check(api_url, key):
    # Serve the production WebAssembly output with a transient, public API address.
    root = Path(os.environ["MEMORY_BROWSER_ROOT"]).resolve()
    assert (root / "index.html").is_file()

    class Static(SimpleHTTPRequestHandler):
        def __init__(self, *args, **kwargs):
            super().__init__(*args, directory=str(root), **kwargs)

        def log_message(self, *args):
            pass

        def do_GET(self):
            path = self.path.partition("?")[0]
            if path == "/appsettings.json":
                body = json.dumps({"Tenant": {"ApiBaseUrl": api_url + "/"}}).encode()
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
                return
            if path in {"/", "/login", "/demo", "/evidence", "/skills", "/search", "/ranking"}:
                self.path = "/index.html"
            super().do_GET()

    with ThreadingHTTPServer(("127.0.0.1", 29762), Static) as server:
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        try:
            print(run("node", "tests/browser/connected.mjs", MEMORY_DISPOSABLE_KEY=key,
                      MEMORY_WEB_ORIGIN="http://127.0.0.1:29762").strip())
        finally:
            server.shutdown()
            thread.join()


def restore_check(ids, note_id):
    destination = "memory_restore"
    run("createdb", destination)
    restored = admin.replace("Database=" + DB + ";", "Database=" + destination + ";")
    run("psql", "-X", "-v", "ON_ERROR_STOP=1", "-d", destination, "-f", "scripts/init-db.sql")
    run("dotnet", API, "--migrate", Storage__ConnectionString=restored)

    def query(statement):
        return run("psql", "-XAt", "-d", destination, "-v", "ON_ERROR_STOP=1", "-c", statement).strip()

    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp) / "harbor.json"
        run("dotnet", CLI, "backup", "dump", "--org", ids["OrganizationId"],
            "--output", path, MEMORY_CONNSTR=admin)
        data = json.loads(path.read_text())
        assert data["dump_version"] == 2 and len(data["projects"]) == 1
        assert data["episodes"] and all(isinstance(row["metadata"], dict) for row in data["episodes"])
        invalid_flags = sp.run(["dotnet", CLI, "backup", "dump", "--org", ids["OrganizationId"],
                                "--output", path, "--connection-string"],
                               env={**env, "MEMORY_CONNSTR": admin}, capture_output=True, timeout=30)
        assert invalid_flags.returncode != 0 and json.loads(path.read_text()) == data
        assert data["notes"][0]["id"] == note_id and data["notes"][0]["superseded_at"]
        bad = Path(temp) / "incomplete.json"
        data["notes"][0]["content"] = None
        bad.write_text(json.dumps(data))
        command = ["dotnet", CLI, "backup", "restore", "--input"]
        invalid = sp.run([*command, bad], env={**env, "MEMORY_CONNSTR": restored},
                         capture_output=True, timeout=30)
        assert invalid.returncode != 0
        assert query("SELECT count(*) FROM memory.organizations") == "0"
        run(*command, path, MEMORY_CONNSTR=restored)
        assert query("SELECT count(*) FROM memory.notes WHERE superseded_at IS NOT NULL AND "
                     "kind = 2 AND content_tsv @@ plainto_tsquery('simple', 'night ferry')") == "1"
        assert query("SELECT count(*) FROM memory.episodes WHERE jsonb_typeof(metadata) = 'object'") == str(len(data["episodes"]))
        assert query("SELECT count(*) FROM memory.api_keys") == "0"
        assert query("SELECT count(*) FROM memory.projects") == "1"
        assert query("SELECT id FROM memory.notes") == note_id
        conflict = sp.run([*command, path], env={**env, "MEMORY_CONNSTR": restored},
                          capture_output=True, timeout=30)
        assert conflict.returncode != 0 and query("SELECT count(*) FROM memory.notes") == "1"
        legacy = json.loads(path.read_text())
        legacy["dump_version"] = 1
        del legacy["image_embeddings"]
        for note in legacy["notes"]:
            del note["kind"], note["memory_type"]
        for episode in legacy["episodes"]:
            episode["metadata"] = json.dumps(episode["metadata"])
        legacy_path = Path(temp) / "legacy.json"
        legacy_path.write_text(json.dumps(legacy))
        old = "memory_legacy"
        run("createdb", old)
        old_conn = admin.replace("Database=" + DB + ";", "Database=" + old + ";")
        run("psql", "-X", "-v", "ON_ERROR_STOP=1", "-d", old, "-f", "scripts/init-db.sql")
        run("dotnet", API, "--migrate", Storage__ConnectionString=old_conn)
        run(*command, legacy_path, MEMORY_CONNSTR=old_conn)
        assert run("psql", "-XAt", "-d", old, "-c",
                   "SELECT count(*) FROM memory.notes WHERE kind=0 AND memory_type=0").strip() == "1"
        assert run("psql", "-XAt", "-d", old, "-c",
                   "SELECT count(*) FROM memory.episodes WHERE jsonb_typeof(metadata)='object'").strip() == str(len(legacy["episodes"]))
        print("Restored v1 and v2 notes, history, text index and metadata. Invalid input and conflicting writes rolled back.")


def main():
    if os.environ.get("MEMORY_BROWSER_ROOT"):
        env["Cors__AllowedOrigins__0"] = "http://127.0.0.1:29762"
    run("createdb", DB)
    run("psql", "-X", "-v", "ON_ERROR_STOP=1", "-d", DB, "-f", "scripts/init-db.sql")
    for _ in range(2):
        run("dotnet", API, "--migrate", Storage__ConnectionString=admin)
    ids, key = seed(1)
    _, other = seed(2)
    query = {"query": "night ferry", "maxBytes": 320}
    line = "The night ferry boards at Pier 12. Pier 4 is for freight only."
    source = "🚢 " + "Harbor update. " * 36 + "\r\n" + line + "\r\n" + "Afternoon. " * 40
    with serve() as url:
        assert request(url, "/api/ready")[0] == {"ready": True}
        spec, _ = request(url, "/openapi/v1.json")
        assert {"/api/recall", "/api/recall/verify"} <= set(spec["paths"])
        request(url, "/api/recall", data=query, status=401)
        request(url, "/api/search", key, {"query": "ferry", "kinds": ["absent"]}, 400)
        request(url, "/api/search", key, {"query": "ferry", "memoryTypes": ["absent"]}, 400)
        assert request(url, "/api/skill-automation/", key)[0]["mode"] == "Suggest"
        request(url, "/api/skill-automation/mode", key, {"mode": "AutoExecute"}, 204, "PUT")
        assert request(url, "/api/skill-automation/", key)[0]["mode"] == "AutoExecute"
        assert request(url, "/api/skill-automation/", other)[0]["mode"] == "Suggest"
        request(url, "/api/skill-automation/mode", key, {"mode": "other"}, 400, "PUT")
        request(url, "/api/recall", key, {**query, "mode": "unknown"}, status=400)
        request(url, "/api/recall", key, {**query, "maxBytes": 255}, status=400)
        notes = {"notes": [{"content": source, "kind": "Decision"}]}
        imported, _ = request(url, "/api/notes/import", key, notes, 201)
        note_id, = imported["importedIds"]
        again, _ = request(url, "/api/notes/import", key, notes)
        assert again["skippedDuplicateCount"] == 1
        # Explicit full text uses the real database and no provider.
        search = {
            "query": "night ferry", "maxResults": 1, "kinds": ["Decision"],
            "since": "2000-01-01T10:00:00+02:00", "until": "2100-01-01T10:00:00+02:00",
            "route": {
                "useVectorSearch": False, "useImageSearch": False, "useGraph": False,
                "useQueryExpansion": False, "useReranker": False, "useBm25Search": True,
                "bm25Weight": 1.5,
            },
        }
        # Import trims the trailing space in this fixture. Budget the stored text.
        stored = request(url, "/api/notes/" + note_id, key)[0]["content"]
        assert stored == source.strip()
        cost = 32 + math.ceil((len(stored.encode("utf-16-le")) // 2) / 3.8)
        exact, _ = request(url, "/api/search", key, {**search, "maxTokens": cost})
        assert exact["totalCandidates"] == 1 and not exact["abstain"]
        assert exact["budget"] == {"limit": cost, "estimatedTokens": cost, "skippedNotes": 0}
        hit, = exact["hits"]
        assert hit["noteId"] == note_id and hit["content"] == stored
        fusion = hit["provenance"]["fusion"]
        assert fusion["fullTextRank"] == 1 and fusion["fullTextWeight"] == 1.5
        assert fusion["textVectorRank"] is None and fusion["graphRank"] is None and fusion["imageRank"] is None
        assert math.isclose(fusion["score"], 1.5 / 61)
        assert exact["route"]["bm25Weight"] == 1.5
        # Turning off vector voting makes alternate embeddings unnecessary.
        text_route = {**search["route"], "useVectorSearch": True, "vectorWeight": 0,
                      "useImageSearch": True, "imageWeight": 0, "useGraph": True, "graphWeight": 0,
                      "useQueryExpansion": True, "variants": ["unused"], "maxResults": 0}
        text, _ = request(url, "/api/search", key, {**search, "maxResults": 7, "route": text_route})
        assert text["route"]["maxResults"] == 7
        assert text["route"]["queryVariants"] == ["night ferry"]
        assert not text["route"]["useQueryExpansion"] and not text["route"]["useVectorSearch"]
        assert not text["route"]["useImageSearch"] and not text["route"]["useGraph"]
        assert [row["noteId"] for row in text["hits"]] == [note_id]
        disabled = {**text_route, "bm25Weight": 0}
        none, _ = request(url, "/api/search", key, {**search, "route": disabled})
        assert not none["route"]["useBm25Search"] and none["hits"] == []
        short, _ = request(url, "/api/search", key, {**search, "maxTokens": cost - 1})
        assert short["abstain"] and short["hits"] == [] and short["budget"]["skippedNotes"] == 1
        assert short["budget"]["estimatedTokens"] == 0
        assert request(url, "/api/search", key, {**search, "kinds": ["Error"]})[0]["hits"] == []
        assert request(url, "/api/search", other, search)[0]["hits"] == []
        print("Full-text ranking, route weights, UTC filters and whole-note token limits verified.")
        packet, raw = request(url, "/api/recall", key, query)
        assert len(raw) <= 320 and packet["status"] == "ok", packet["status"]
        quote, = packet["items"]
        assert quote["partial"] and quote["noteId"] == note_id and quote["text"] == line
        span = source.encode("utf-16-le")[2 * quote["start"]:2 * quote["end"]]
        assert span.decode("utf-16-le") == quote["text"]
        proof = {field: quote[field] for field in ("noteId", "start", "text")}
        assert request(url, "/api/recall/verify", key, proof)[0] == {"verified": True}
        assert request(url, "/api/recall/verify", key, {**proof, "start": 1})[0] == {"verified": False}
        assert request(url, "/api/recall/verify", other, proof)[0] == {"verified": False}
        assert request(url, "/api/recall", other, query)[0]["status"] == "no_matches"
        assert mcp(url, key, query) == raw
        assert json.loads(mcp(url, key, proof, "verify_memory_quote"))["verified"]
        # The second project has two revisions. A missing replacement must leave its original active.
        revisions, _ = request(url, "/api/notes/import", other, {"notes": [
            {"content": "Morning ferry uses Pier 4."}, {"content": "Morning ferry uses Pier 8."}]}, 201)
        first, second = revisions["importedIds"]
        correction = {"noteId": first, "replacementNoteId": note_id, "reason": "Revised schedule"}
        assert not json.loads(mcp(url, other, correction, "supersede_note"))["success"]
        assert request(url, "/api/notes/" + first, other)[0]["isSuperseded"] is False
        correction["replacementNoteId"] = second
        assert json.loads(mcp(url, other, correction, "supersede_note"))["success"]
        active, _ = request(url, "/api/recall", other, {"query": "morning ferry"})
        assert [x["noteId"] for x in active["items"]] == [second]
        assert request(url, "/api/notes/export?format=json", key)[0]["activeNoteCount"] == 1
        assert request(url, "/api/hygiene/summary", key)[0]["activeCount"] == 1
        _, archive = request(url, "/api/backup/download", key)
        message = Request(url + "/api/backup/verify", data=archive, headers={
            "Content-Type": "application/zip", "Authorization": "Bearer " + key})
        with urlopen(message, timeout=15) as result:
            assert json.load(result)["isValid"]
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "project.zip"
            path.write_bytes(archive)
            run("dotnet", CLI, "backup", "verify", "--input", path, "--json")
        if os.environ.get("MEMORY_BROWSER_ROOT"):
            browser_check(url, key)
        print("HTTP and MCP returned the same bounded JSON. Active quote and second tenant checked.")
    with serve() as url:
        assert request(url, "/api/recall", key, query)[1] == raw
        assert request(url, "/api/skill-automation/", key)[0]["mode"] == "AutoExecute"
        request(url, "/api/notes/" + note_id, key, method="DELETE", status=204)
        assert request(url, "/api/recall/verify", key, proof)[0] == {"verified": False}
        assert request(url, "/api/recall", key, query)[0]["status"] == "no_matches"
        print("Restart preserved recall. Supersession invalidated the quote and removed the hit.")
    restore_check(ids, note_id)


if __name__ == "__main__":
    main()
