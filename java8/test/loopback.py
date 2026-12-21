"""Run the Java checks against temporary loopback-only SSH and SFTP endpoints."""
import asyncio
import os
from pathlib import Path
import secrets
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "test-lib"))
import asyncssh

keepalive_probes = []


class Server(asyncssh.SSHServer):
    def connection_made(self, conn):
        if "--keepalive" in sys.argv:
            started = time.monotonic()

            def keepalive(packet):
                packet.check_end()
                port = conn.get_extra_info("sockname")[1]
                keepalive_probes.append((port, started))
                print("SSH keepalive received", "target" if port == target else "jump",
                      "after %.1fs" % (time.monotonic() - started), flush=True)
                conn._report_global_response(True)

            conn._process_keepalive_at_jcraft_dot_com_global_request = keepalive

    def password_auth_supported(self):
        return True

    def validate_password(self, username, password):
        return username == "test" and secrets.compare_digest(password, secret)

    def connection_requested(self, dest_host, dest_port, orig_host, orig_port):
        return dest_host == "127.0.0.1" and dest_port == target


async def echo(process):
    process.stdout.write("remote-ready\n")
    frame = 0
    try:
        while True:
            try:
                char = await process.stdin.read(1)
            except asyncssh.TerminalSizeChanged:
                continue
            if not char:
                break
            if char == "\x05" and "--latency" in sys.argv:
                # Synthetic directory listing, alternate screen, half-page scroll and exit.
                mode = frame % 4
                prefix = ("\x1b[2J", "\x1b[?1049h\x1b[2J", "\x1b[16S", "\x1b[?1049l")[mode]
                lines = []
                for i in range(17 if mode == 2 else 1, (20, 33, 33, 1)[mode]):
                    line = ("\x1b[1;34mdir-%02d\x1b[0m    file.txt    " % i) * 4 if not mode else (
                        f"{i:04}   " + "abc def ghi " * 7)
                    lines.append(f"\x1b[{i};1H{line}")
                process.stdout.write(prefix + "".join(lines) + f"\x1b[1;1Hframe{frame:03}")
                frame += 1
            elif char == "\f":
                cols, rows = process.term_size[:2]
                process.stdout.write(f"\x1b[2J\x1b[H{process.term_type} {cols}x{rows}")
            elif char == "\x04":
                # Exercise full-screen mode and output larger than the pending terminal buffer.
                rows = "".join(f"{i} 中文 abcdefghijklmnopqrstuvwxyz 0123456789\r\n" for i in range(2048))
                process.stdout.write("\x1b[?1049h" + rows + "\x1b[?1049l\x1b[2J\x1b[Hburst-done")
            else:
                process.stdout.write(char)
    except asyncssh.BreakReceived:
        pass
    process.exit(0)


async def main():
    global secret, target
    secret = secrets.token_hex(18)
    key = asyncssh.generate_private_key("ssh-ed25519")
    jump_key = asyncssh.generate_private_key("ecdsa-sha2-nistp256")
    with tempfile.TemporaryDirectory() as directory:
        async with asyncssh.listen(
            "127.0.0.1", 0, server_factory=Server,
            server_host_keys=[key],
            process_factory=echo, line_editor=False,
            sftp_factory=lambda chan: asyncssh.SFTPServer(chan, chroot=directory)
        ) as server, asyncssh.listen(
            "127.0.0.1", 0, server_factory=Server,
            server_host_keys=[jump_key]
        ) as jump:
            target = server.get_port()
            env = dict(os.environ, SR_TEST_PORT=str(target), SR_TEST_PIN=key.get_fingerprint(),
                       SR_TEST_JUMP=str(jump.get_port()), SR_TEST_PASS=secret)
            command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass",
                       "-File", str(ROOT / "build.ps1"), "-Test"]
            if "--package" in sys.argv:
                command.append("-Package")
            if "--keepalive" in sys.argv:
                env["SR_TEST_KEEPALIVE"] = "1"
            if "--latency" in sys.argv:
                env["SR_LATENCY_JUMP_PIN"] = jump_key.get_fingerprint()
            result = await asyncio.to_thread(subprocess.call, command, cwd=ROOT, env=env)
            if not result and "--keepalive" in sys.argv:
                sessions = {start for port, start in keepalive_probes if port == target}
                if len(sessions) < 2:
                    raise AssertionError("Expected keepalive on both direct SSH and tunneled SFTP")
            return result


if __name__ == "__main__":
    if sys.platform == "win32":
        asyncio.set_event_loop_policy(asyncio.WindowsSelectorEventLoopPolicy())
    raise SystemExit(asyncio.run(main()))
