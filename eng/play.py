#!/usr/bin/env python3
"""Play and edit the game of this checkout from a shell. Works in any worktree and always uses its code.

  eng/play.py tools                                 list the tools
  eng/play.py help TOOL                             what a tool does and what it takes
  eng/play.py TOOL ['{"player": "Alice"}']          call a tool
  eng/play.py stop                                  end the game and the tools

The first call builds and starts `crybits mcp` for this checkout and keeps it running, so a game
lives on between calls. Run `stop` after changing code, and when finished. It ends by itself after
30 idle minutes. Pictures are saved and their path is printed.
"""
import base64, hashlib, json, os, pathlib, signal, socket, subprocess, sys, tempfile, time

ROOT = pathlib.Path(__file__).resolve().parent.parent
# A socket path must be short, so it is not in the worktree.
SOCKET = pathlib.Path(tempfile.gettempdir()) / f"crybits-play-{hashlib.sha256(str(ROOT).encode()).hexdigest()[:12]}.sock"
OUT = ROOT / "artifacts" / "play"
IDLE_SECONDS = 30 * 60


def serve():
    env = {**os.environ, "CRYBITS_ROOT": str(ROOT)}
    log = open(OUT / "server.log", "w")
    built = subprocess.run(["dotnet", "build", "src/CryBits.Cli", "--nologo", "-v", "q"], cwd=ROOT, stdout=log, stderr=log)
    if built.returncode:
        raise SystemExit(1)
    mcp = subprocess.Popen(["dotnet", str(ROOT / "artifacts/bin/CryBits.Cli/debug/crybits.dll"), "mcp"], cwd=ROOT, env=env,
                           stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=log, text=True, start_new_session=True)
    number = 0

    def request(method, params):
        nonlocal number
        number += 1
        mcp.stdin.write(json.dumps({"jsonrpc": "2.0", "id": number, "method": method, "params": params}) + "\n")
        mcp.stdin.flush()
        for line in mcp.stdout:
            answer = json.loads(line)
            if answer.get("id") == number and "method" not in answer:
                return answer
        raise SystemExit("the tools stopped; see artifacts/play/server.log")

    try:
        request("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "play", "version": "1"}})
        mcp.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
        mcp.stdin.flush()
        with socket.socket(socket.AF_UNIX) as listener:
            listener.bind(str(SOCKET))
            os.chmod(SOCKET, 0o600)
            listener.listen()
            listener.settimeout(IDLE_SECONDS)
            while True:
                try:
                    client, _ = listener.accept()
                except TimeoutError:
                    return
                with client, client.makefile("rw") as stream:
                    message = json.loads(stream.readline())
                    if message["method"] == "stop":
                        return
                    try:
                        stream.write(json.dumps(request(message["method"], message["params"])) + "\n")
                        stream.flush()
                    except BrokenPipeError:
                        pass  # the caller gave up; the game goes on
    finally:
        SOCKET.unlink(missing_ok=True)
        # Closing its input lets the tools stop the game server and windows they started.
        mcp.stdin.close()
        try:
            mcp.wait(15)
        except subprocess.TimeoutExpired:
            os.killpg(mcp.pid, signal.SIGKILL)


def send(method, params):
    with socket.socket(socket.AF_UNIX) as client:
        client.connect(str(SOCKET))
        with client.makefile("rw") as stream:
            stream.write(json.dumps({"method": method, "params": params}) + "\n")
            stream.flush()
            line = stream.readline()
            return json.loads(line) if line else None


def main(arguments):
    if not arguments or arguments[0] in ("-h", "--help"):
        print(__doc__)
        return 0
    if arguments[0] == "--serve":
        serve()
        return 0
    alive = SOCKET.exists()
    if arguments[0] == "stop":
        if alive:
            try:
                send("stop", {})
            except OSError:
                SOCKET.unlink(missing_ok=True)
        print("stopped")
        return 0
    if alive:
        try:
            return show(arguments)
        except (ConnectionRefusedError, FileNotFoundError):
            SOCKET.unlink(missing_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    server = subprocess.Popen([sys.executable, __file__, "--serve"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                              stderr=open(OUT / "error.log", "w"), start_new_session=True)
    while not SOCKET.exists():
        if server.poll() is not None:
            print((OUT / "server.log").read_text()[-2000:] + (OUT / "error.log").read_text()[-2000:], file=sys.stderr)
            return 1
        time.sleep(0.2)
    return show(arguments)


def show(arguments):
    name = arguments[0]
    if name in ("tools", "help"):
        for tool in sorted(send("tools/list", {})["result"]["tools"], key=lambda t: t["name"]):
            if name == "tools":
                print(f"{tool['name']:22}{tool.get('description', '').split('. ')[0][:110]}")
            elif tool["name"] in arguments[1:]:
                print(json.dumps(tool, indent=1))
        return 0
    answer = send("tools/call", {"name": name, "arguments": json.loads(arguments[1]) if len(arguments) > 1 else {}})
    if answer is None or "error" in answer:
        print("the tools stopped" if answer is None else answer["error"]["message"], file=sys.stderr)
        return 1
    for part in answer["result"].get("content", []):
        if part["type"] == "image":
            picture = OUT / f"{time.strftime('%H%M%S')}-{name}-{time.time_ns() % 1000}.{part['mimeType'].split('/')[-1]}"
            picture.write_bytes(base64.b64decode(part["data"]))
            print(f"picture: {picture}")
        else:
            print(part.get("text", ""))
    return 1 if answer["result"].get("isError") else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
