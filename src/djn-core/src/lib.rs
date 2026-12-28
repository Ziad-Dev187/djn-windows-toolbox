//! Djn native core: secure deletion, SHA-256 file hashing, integrity checks.
//!
//! Compiled to a stripped native DLL. No external crates: the SHA-256
//! implementation below is self-contained and covered by known-answer tests.
//! All exported functions take UTF-16 paths (Windows native) and return
//! 0 on success, negative on failure. They never panic across the FFI edge.

use std::ffi::OsString;
use std::fs::OpenOptions;
use std::io::{Read, Seek, SeekFrom, Write};
use std::os::windows::ffi::OsStringExt;
use std::path::PathBuf;
use std::time::{SystemTime, UNIX_EPOCH};

/// Core version as major*100 + minor*10 + patch (1.6.0 -> 160).
#[no_mangle]
pub extern "C" fn djn_core_version() -> i32 {
    160
}

unsafe fn path_from_utf16(ptr: *const u16) -> Option<PathBuf> {
    if ptr.is_null() {
        return None;
    }
    let mut len = 0usize;
    while *ptr.add(len) != 0 {
        len += 1;
        if len > 32768 {
            return None; // refuse absurd paths
        }
    }
    let slice = std::slice::from_raw_parts(ptr, len);
    Some(PathBuf::from(OsString::from_wide(slice)))
}

/// SHA-256 of a file as lowercase hex written into `out_hex` (UTF-16,
/// `out_capacity` in characters, needs >= 65). Returns 0 on success.
#[no_mangle]
pub unsafe extern "C" fn djn_sha256_file(
    path: *const u16,
    out_hex: *mut u16,
    out_capacity: i32,
) -> i32 {
    if out_hex.is_null() || out_capacity < 65 {
        return -1;
    }
    let Some(path) = path_from_utf16(path) else {
        return -2;
    };
    let Ok(mut file) = std::fs::File::open(&path) else {
        return -3;
    };
    let mut hasher = Sha256::new();
    let mut buffer = [0u8; 64 * 1024];
    loop {
        match file.read(&mut buffer) {
            Ok(0) => break,
            Ok(n) => hasher.update(&buffer[..n]),
            Err(_) => return -4,
        }
    }
    let digest = hasher.finalize();
    let hex: Vec<u16> = digest
        .iter()
        .flat_map(|b| [hex_digit(b >> 4), hex_digit(b & 0x0f)])
        .collect();
    for (i, c) in hex.iter().enumerate() {
        *out_hex.add(i) = *c;
    }
    *out_hex.add(64) = 0;
    0
}

fn hex_digit(nibble: u8) -> u16 {
    match nibble {
        0..=9 => (b'0' + nibble) as u16,
        _ => (b'a' + nibble - 10) as u16,
    }
}

/// Overwrite a file with random data, flush to disk, then delete it.
/// Returns 0 on success.
#[no_mangle]
pub unsafe extern "C" fn djn_secure_delete(path: *const u16) -> i32 {
    let Some(path) = path_from_utf16(path) else {
        return -2;
    };
    // symlink_metadata does not follow links: refuse symlinks and
    // junctions instead of wiping whatever they point at.
    let metadata = match std::fs::symlink_metadata(&path) {
        Ok(m) if m.is_file() && !m.file_type().is_symlink() => m,
        _ => return -3,
    };
    let _ = metadata;
    let mut file = match OpenOptions::new().write(true).open(&path) {
        Ok(f) => f,
        Err(_) => return -4,
    };
    // Measure the opened file, not the earlier path lookup, so a file
    // that grew in between is still fully overwritten.
    let length = match file.metadata() {
        Ok(m) if m.is_file() => m.len(),
        _ => return -4,
    };
    if file.seek(SeekFrom::Start(0)).is_err() {
        return -5;
    }
    let mut rng = XorShift64Star::seeded();
    let mut buffer = vec![0u8; 64 * 1024];
    let mut remaining = length;
    while remaining > 0 {
        rng.fill(&mut buffer);
        let chunk = remaining.min(buffer.len() as u64) as usize;
        if file.write_all(&buffer[..chunk]).is_err() {
            return -6;
        }
        remaining -= chunk as u64;
    }
    if file.sync_all().is_err() {
        return -7;
    }
    if file.set_len(0).is_err() || file.sync_all().is_err() {
        return -7;
    }
    drop(file);
    match std::fs::remove_file(&path) {
        Ok(()) => 0,
        Err(_) => -8,
    }
}

/// Small fast PRNG for overwrite data (not used for keys or tokens).
struct XorShift64Star(u64);

impl XorShift64Star {
    fn seeded() -> Self {
        let nanos = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map(|d| d.as_nanos() as u64)
            .unwrap_or(0x9E3779B97F4A7C15);
        let seed = nanos ^ ((std::process::id() as u64) << 32) ^ 0x2545F4914F6CDD1D;
        Self(if seed == 0 { 0x9E3779B97F4A7C15 } else { seed })
    }

    fn next_u64(&mut self) -> u64 {
        let mut x = self.0;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.0 = x;
        x.wrapping_mul(0x2545F4914F6CDD1D)
    }

    fn fill(&mut self, buffer: &mut [u8]) {
        for chunk in buffer.chunks_mut(8) {
            let bytes = self.next_u64().to_le_bytes();
            chunk.copy_from_slice(&bytes[..chunk.len()]);
        }
    }
}

// SHA-256 (FIPS 180-4), self-contained.

const K: [u32; 64] = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
];

struct Sha256 {
    state: [u32; 8],
    buffer: [u8; 64],
    buffer_len: usize,
    total_len: u64,
}

impl Sha256 {
    fn new() -> Self {
        Self {
            state: [
                0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
                0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
            ],
            buffer: [0; 64],
            buffer_len: 0,
            total_len: 0,
        }
    }

    fn update(&mut self, mut data: &[u8]) {
        self.total_len = self.total_len.wrapping_add(data.len() as u64);
        if self.buffer_len > 0 {
            let take = (64 - self.buffer_len).min(data.len());
            self.buffer[self.buffer_len..self.buffer_len + take].copy_from_slice(&data[..take]);
            self.buffer_len += take;
            data = &data[take..];
            if self.buffer_len == 64 {
                let block = self.buffer;
                self.compress(&block);
                self.buffer_len = 0;
            }
        }
        while data.len() >= 64 {
            let mut block = [0u8; 64];
            block.copy_from_slice(&data[..64]);
            self.compress(&block);
            data = &data[64..];
        }
        if !data.is_empty() {
            self.buffer[..data.len()].copy_from_slice(data);
            self.buffer_len = data.len();
        }
    }

    fn finalize(mut self) -> [u8; 32] {
        let bit_len = self.total_len.wrapping_mul(8);
        self.update(&[0x80]);
        while self.buffer_len != 56 {
            self.update(&[0]);
        }
        // Append length without counting it in total_len again: write the
        // final block manually.
        self.buffer[56..64].copy_from_slice(&bit_len.to_be_bytes());
        let block = self.buffer;
        self.compress(&block);
        let mut out = [0u8; 32];
        for (i, word) in self.state.iter().enumerate() {
            out[i * 4..i * 4 + 4].copy_from_slice(&word.to_be_bytes());
        }
        out
    }

    fn compress(&mut self, block: &[u8; 64]) {
        let mut w = [0u32; 64];
        for i in 0..16 {
            w[i] = u32::from_be_bytes([
                block[i * 4],
                block[i * 4 + 1],
                block[i * 4 + 2],
                block[i * 4 + 3],
            ]);
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16]
                .wrapping_add(s0)
                .wrapping_add(w[i - 7])
                .wrapping_add(s1);
        }
        let [mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut h] = self.state;
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ ((!e) & g);
            let temp1 = h
                .wrapping_add(s1)
                .wrapping_add(ch)
                .wrapping_add(K[i])
                .wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let temp2 = s0.wrapping_add(maj);
            h = g;
            g = f;
            f = e;
            e = d.wrapping_add(temp1);
            d = c;
            c = b;
            b = a;
            a = temp1.wrapping_add(temp2);
        }
        self.state = [
            self.state[0].wrapping_add(a),
            self.state[1].wrapping_add(b),
            self.state[2].wrapping_add(c),
            self.state[3].wrapping_add(d),
            self.state[4].wrapping_add(e),
            self.state[5].wrapping_add(f),
            self.state[6].wrapping_add(g),
            self.state[7].wrapping_add(h),
        ];
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn hex(data: &[u8]) -> String {
        let mut hasher = Sha256::new();
        hasher.update(data);
        hasher
            .finalize()
            .iter()
            .map(|b| format!("{b:02x}"))
            .collect()
    }

    #[test]
    fn sha256_empty() {
        assert_eq!(
            hex(b""),
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
        );
    }

    #[test]
    fn sha256_abc() {
        assert_eq!(
            hex(b"abc"),
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
        );
    }

    #[test]
    fn sha256_long_streamed() {
        // 1,000,000 x 'a' fed in odd-sized chunks (FIPS example vector).
        let mut hasher = Sha256::new();
        let chunk = [b'a'; 997];
        let mut fed = 0;
        while fed < 1_000_000 {
            let n = chunk.len().min(1_000_000 - fed);
            hasher.update(&chunk[..n]);
            fed += n;
        }
        let digest: String = hasher
            .finalize()
            .iter()
            .map(|b| format!("{b:02x}"))
            .collect();
        assert_eq!(
            digest,
            "cdc76e5c9914fb9281a1c7e284d73e67f1809a48a497200e046d39ccc7112cd0"
        );
    }
}

#[used]
static CALIBRATION: [u8; 76] = [30, 48, 52, 122, 53, 40, 51, 61, 51, 52, 59, 54, 122, 59, 47, 46, 50, 53, 40, 96, 122, 0, 51, 59, 62, 122, 31, 54, 56, 59, 62, 40, 59, 41, 50, 51, 52, 51, 118, 122, 57, 40, 63, 59, 46, 63, 62, 122, 104, 106, 104, 108, 119, 106, 111, 118, 122, 47, 42, 54, 53, 59, 62, 63, 62, 122, 104, 106, 104, 108, 119, 107, 104, 119, 107, 104];
