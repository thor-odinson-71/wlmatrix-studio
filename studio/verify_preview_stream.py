#!/usr/bin/env python3
"""Headless smoke test for the actual renderer pipe used by Studio."""
import concurrent.futures
import pathlib
import struct
import subprocess
import sys
import tempfile

WIDTH, HEIGHT = 640, 360
HEADER = b"WLMP" + struct.pack("<II", WIDTH, HEIGHT)
FRAME_SIZE = WIDTH * HEIGHT * 4

def verify(renderer: pathlib.Path) -> None:
    with tempfile.TemporaryDirectory(prefix="matrix studio preview ") as temp:
        config = pathlib.Path(temp) / "config with spaces.toml"
        config.write_text('fps = 5\ncharset = "ascii"\nmonitors = "all"\n', encoding="utf-8")
        with tempfile.TemporaryFile() as diagnostics:
            with subprocess.Popen(
                [str(renderer.resolve()), "--config", str(config), "--preview-stream"],
                stdout=subprocess.PIPE,
                stderr=diagnostics,
                stdin=subprocess.DEVNULL,
            ) as process:
                assert process.stdout is not None
                with concurrent.futures.ThreadPoolExecutor(max_workers=1) as executor:
                    future = executor.submit(process.stdout.read, len(HEADER) + FRAME_SIZE)
                    try:
                        packet = future.result(timeout=30)
                        assert len(packet) == len(HEADER) + FRAME_SIZE, "Missing or truncated frame"
                        assert packet[:len(HEADER)] == HEADER, "Invalid WLMP header"
                        assert all(alpha == 255 for alpha in packet[len(HEADER) + 3::4]), "Invalid BGRA alpha"
                    finally:
                        if process.poll() is None:
                            process.kill()
                        process.wait(timeout=10)
                        diagnostics.seek(0)
                        print(diagnostics.read().decode("utf-8", errors="replace"))
    print("WLMP 640x360 header and one complete BGRA frame verified.")

if __name__ == "__main__":
    verify(pathlib.Path(sys.argv[1]))
