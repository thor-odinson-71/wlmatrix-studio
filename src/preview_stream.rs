//! Headless Studio transport. The fullscreen renderer and input handling are untouched.
use super::{die, render_layers, App, Config};
use std::io::{self, Write};
use std::time::{Duration, Instant};

const WIDTH: usize = 640;
const HEIGHT: usize = 360;
const MAX_FPS: u64 = 15;

fn header() -> [u8; 12] {
    let mut result = [0; 12];
    result[..4].copy_from_slice(b"WLMP");
    result[4..8].copy_from_slice(&(WIDTH as u32).to_le_bytes());
    result[8..12].copy_from_slice(&(HEIGHT as u32).to_le_bytes());
    result
}

fn encode_bgra(pixels: &[u32], bytes: &mut [u8]) {
    assert_eq!(bytes.len(), pixels.len() * 4);
    for (&pixel, bgra) in pixels.iter().zip(bytes.chunks_exact_mut(4)) {
        bgra.copy_from_slice(&(pixel | 0xff00_0000).to_le_bytes());
    }
}

fn stream(cfg: &Config, out: &mut impl Write) -> io::Result<()> {
    // The identical App, font cache, rain layers, image/text masks and bloom as fullscreen.
    let mut app = App::new(cfg);
    app.rebuild_grid(WIDTH, HEIGHT);
    for _ in 0..80 {
        app.step(0.05);
    }
    let period = Duration::from_secs_f64(1.0 / cfg.fps.clamp(1, MAX_FPS) as f64);
    let mut pixels = vec![0u32; WIDTH * HEIGHT];
    let mut bytes = vec![0u8; pixels.len() * 4];
    out.write_all(&header())?;
    out.flush()?;
    let mut previous = Instant::now();
    loop {
        let start = Instant::now();
        app.step((start - previous).as_secs_f32().min(1.0));
        previous = start;
        render_layers(
            &mut pixels, WIDTH, HEIGHT, &app.layers, app.head, app.trail, cfg.glow,
            &app.ghost_weights, &app.ghost_idx, app.mask_intensity, app.mask_contrast,
        );
        encode_bgra(&pixels, &mut bytes);
        out.write_all(&bytes)?;
        out.flush()?;
        std::thread::sleep(period.saturating_sub(start.elapsed()));
    }
}

pub(super) fn run(cfg: &Config) {
    let stdout = io::stdout();
    let mut out = io::BufWriter::new(stdout.lock());
    if let Err(err) = stream(cfg, &mut out) {
        // Closing the read end is a normal way to stop a headless preview.
        if err.kind() != io::ErrorKind::BrokenPipe {
            die(&format!("preview stream: {err}"));
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn header_is_wlmp_little_endian() {
        assert_eq!(header(), *b"WLMP\x80\x02\x00\x00\x68\x01\x00\x00");
    }

    #[test]
    fn pixel_order_is_opaque_bgra() {
        let mut bytes = [0; 12];
        encode_bgra(&[0x0012_3456, 0x0000_0000, 0x00ff_ffff], &mut bytes);
        assert_eq!(bytes, [0x56, 0x34, 0x12, 0xff, 0, 0, 0, 0xff, 255, 255, 255, 255]);
    }
}
