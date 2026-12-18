"""Run the Java checks against temporary loopback-only SSH and SFTP endpoints."""
import asyncio
import os
from pathlib import Path
import secrets
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "test-lib"))
import asyncssh


class Server(asyncssh.SSHServer):
    def password_auth_supported(self):
        return True

    def validate_password(self, username, password):
        return username == "test" and secrets.compare_digest(password, secret)

    def connection_requested(self, dest_host, dest_port, orig_host, orig_port):
        return dest_host == "127.0.0.1" and dest_port == target


async def echo(process):
    process.stdout.write("remote-ready\n")
    try:
        while True:
            try:
                line = await process.stdin.readline()
            except asyncssh.TerminalSizeChanged:
                continue
            if not line:
                break
            process.stdout.write(line)
    except asyncssh.BreakReceived:
        pass
    process.exit(0)


async def main():
    global secret, target
    secret = secrets.token_hex(18)
    key = asyncssh.generate_private_key("ssh-ed25519")
    with tempfile.TemporaryDirectory() as directory:
        async with asyncssh.listen(
            "127.0.0.1", 0, server_factory=Server,
            server_host_keys=[key],
            process_factory=echo, line_editor=False,
            sftp_factory=lambda chan: asyncssh.SFTPServer(chan, chroot=directory)
        ) as server, asyncssh.listen(
            "127.0.0.1", 0, server_factory=Server,
            server_host_keys=[asyncssh.generate_private_key("ecdsa-sha2-nistp256")]
        ) as jump:
            target = server.get_port()
            env = dict(os.environ, SR_TEST_PORT=str(target), SR_TEST_PIN=key.get_fingerprint(),
                       SR_TEST_JUMP=str(jump.get_port()), SR_TEST_PASS=secret)
            command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass",
                       "-File", str(ROOT / "build.ps1"), "-Test"]
            if "--package" in sys.argv:
                command.append("-Package")
            return await asyncio.to_thread(subprocess.call, command, cwd=ROOT, env=env)


if __name__ == "__main__":
    if sys.platform == "win32":
        asyncio.set_event_loop_policy(asyncio.WindowsSelectorEventLoopPolicy())
    raise SystemExit(asyncio.run(main()))
