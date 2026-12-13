//! Distancia de dibujado: holds GTA VI's world detail distance scale at the value in `distancia.toml`.
//!
//! The game (Xbox Series build 1.0.2.1, as VODKA or larp maps it) keeps the scale of its object detail distances in a
//! f32 at image + 0xA15E200, which its per-frame LOD code reads. Two places of its own overwrite it: the LOD start-up
//! stores 1.0 there (`vmovups [0xA15E200], xmm0` at +0x1DF504D) and a subsystem init zeroes it (+0x5C7C855). A value
//! set once (by a settings option) is lost after either, so this DLL puts the chosen one back four times a second.
//! AURA (nogueiraaaabb/aura, GPL-3.0) found this and holds it the same way; the places are ToLIManl's (VIctory-Hydra).
//! The code here is Rampa's.
//!
//! `distancia.toml` (next to the DLL, read again when it changes, so a change applies at once):
//!   distancia = 0.75    the scale to hold: 0.25 to 2 (1 is the game's own); lower draws less detail far away
//!   distancia = mirar   change nothing: only log what the game and the runtime leave there
//! `distancia.log` next to it says what was found and what was done.
//!
//! The game is found by its code: a module of at least 16 MB whose bytes at both places above are those of 1.0.2.1.
//! Any other build is logged and left alone.

use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;
use std::time::{Duration, Instant, SystemTime};

use windows_sys::Win32::Foundation::{BOOL, HMODULE, TRUE};
use windows_sys::Win32::System::LibraryLoader::GetModuleFileNameW;
use windows_sys::Win32::System::Memory::{VirtualQuery, MEMORY_BASIC_INFORMATION, MEM_COMMIT, PAGE_EXECUTE_READWRITE,
    PAGE_EXECUTE_WRITECOPY, PAGE_GUARD, PAGE_NOACCESS, PAGE_READWRITE, PAGE_WRITECOPY};
use windows_sys::Win32::System::ProcessStatus::{EnumProcessModules, GetModuleInformation, MODULEINFO};
use windows_sys::Win32::System::SystemServices::DLL_PROCESS_ATTACH;
use windows_sys::Win32::System::Threading::{CreateThread, GetCurrentProcess};

const VERSION: &str = env!("CARGO_PKG_VERSION");
/// The scale (f32), from the image base.
const SCALE: usize = 0x0A15_E200;
/// The game's two writes over it, with their bytes in 1.0.2.1: the build check.
const SITES: [(usize, [u8; 8]); 2] = [
    (0x1DF_504D, [0xC5, 0xF8, 0x11, 0x05, 0xAB, 0x91, 0x36, 0x08]), // vmovups [rip+0x83691AB], xmm0 (1.0, LOD start-up)
    (0x5C7_C855, [0xC5, 0xFC, 0x11, 0x05, 0xA3, 0x19, 0x4E, 0x04]), // vmovups [rip+0x44E19A3], ymm0 (0.0, subsystem init)
];
const DEFAULT: f32 = 0.75;
const TICK: Duration = Duration::from_millis(250);

static mut MODULE: HMODULE = std::ptr::null_mut();
static LOG: Mutex<Option<std::fs::File>> = Mutex::new(None);

fn our_dir() -> PathBuf {
    let mut buf = [0u16; 1024];
    // SAFETY: our own module handle, a buffer of its length.
    let n = unsafe { GetModuleFileNameW(MODULE, buf.as_mut_ptr(), buf.len() as u32) } as usize;
    let path = PathBuf::from(String::from_utf16_lossy(&buf[..n]));
    path.parent().map(|p| p.to_path_buf()).unwrap_or_default()
}

fn log(text: &str) {
    if let Ok(mut f) = LOG.lock() {
        if f.is_none() {
            *f = std::fs::File::create(our_dir().join("distancia.log")).ok();
        }
        if let Some(f) = f.as_mut() {
            let secs = SystemTime::now().duration_since(SystemTime::UNIX_EPOCH).map(|d| d.as_secs()).unwrap_or(0);
            let _ = writeln!(f, "[{secs}] {text}");
            let _ = f.flush();
        }
    }
}

/// What `distancia.toml` asks for.
#[derive(Clone, Copy, PartialEq, Debug)]
enum Want {
    Hold(f32),
    Watch,
}

/// The value of `distancia` in a toml text (the last line wins; `#` and `;` start a comment).
fn parse(text: &str) -> Result<Want, String> {
    let mut found: Option<&str> = None;
    for line in text.lines() {
        let line = line.split(['#', ';']).next().unwrap_or("").trim();
        if let Some((k, v)) = line.split_once('=') {
            if k.trim() == "distancia" {
                found = Some(v.trim().trim_matches('"').trim_matches('\''));
            }
        }
    }
    match found {
        None => Ok(Want::Hold(DEFAULT)),
        Some(v) if v.eq_ignore_ascii_case("mirar") => Ok(Want::Watch),
        Some(v) => match v.replace(',', ".").parse::<f32>() {
            Ok(x) if (0.25..=2.0).contains(&x) => Ok(Want::Hold(x)),
            _ => Err(format!("distancia = {v} is not 0.25 to 2 or mirar")),
        },
    }
}

/// The settings file, read again when its time changes.
struct Settings {
    path: PathBuf,
    stamp: Option<SystemTime>,
    want: Want,
}

impl Settings {
    fn new() -> Self {
        let mut s = Settings { path: our_dir().join("distancia.toml"), stamp: None, want: Want::Hold(DEFAULT) };
        s.refresh(true);
        s
    }

    /// True when what is asked changed.
    fn refresh(&mut self, first: bool) -> bool {
        let stamp = std::fs::metadata(&self.path).and_then(|m| m.modified()).ok();
        if !first && stamp == self.stamp {
            return false;
        }
        self.stamp = stamp;
        let want = match std::fs::read_to_string(&self.path) {
            Ok(text) => match parse(&text) {
                Ok(w) => w,
                Err(e) => {
                    log(&format!("settings: {e}; using {DEFAULT}"));
                    Want::Hold(DEFAULT)
                }
            },
            Err(_) => Want::Hold(DEFAULT),
        };
        let changed = first || want != self.want;
        self.want = want;
        if changed {
            match want {
                Want::Hold(v) => log(&format!("settings: holding the detail distance scale at {v}")),
                Want::Watch => log("settings: mirar: only watching, nothing is written"),
            }
        }
        changed
    }
}

/// `len` bytes at `at` are committed and readable (and writable, if asked).
fn usable(at: usize, len: usize, write: bool) -> bool {
    let mut info: MEMORY_BASIC_INFORMATION = unsafe { std::mem::zeroed() };
    // SAFETY: a query into a struct of its size.
    let got = unsafe { VirtualQuery(at as *const _, &mut info, std::mem::size_of::<MEMORY_BASIC_INFORMATION>()) };
    if got == 0 || info.State != MEM_COMMIT || info.Protect & (PAGE_NOACCESS | PAGE_GUARD) != 0 {
        return false;
    }
    let end = info.BaseAddress as usize + info.RegionSize;
    let writable = info.Protect & (PAGE_READWRITE | PAGE_WRITECOPY | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY) != 0;
    at + len <= end && (!write || writable)
}

/// Whether the image at `base` (of `size` bytes) is 1.0.2.1: both sites hold their bytes.
fn is_build(base: usize, size: usize) -> bool {
    SITES.iter().all(|(rva, bytes)| {
        // SAFETY: inside the image and readable, checked first.
        rva + bytes.len() <= size
            && usable(base + rva, bytes.len(), false)
            && unsafe { std::slice::from_raw_parts((base + rva) as *const u8, bytes.len()) } == bytes
    })
}

enum Scan {
    Game(usize),
    /// Big modules were there, none of them this build (their count).
    Other(usize),
}

fn scan() -> Scan {
    let mut mods = [std::ptr::null_mut::<core::ffi::c_void>(); 1024];
    let mut needed = 0u32;
    // SAFETY: this process, a buffer of its size in bytes.
    let proc = unsafe { GetCurrentProcess() };
    if unsafe { EnumProcessModules(proc, mods.as_mut_ptr(), std::mem::size_of_val(&mods) as u32, &mut needed) } == 0 {
        return Scan::Other(0);
    }
    let n = (needed as usize / std::mem::size_of::<HMODULE>()).min(mods.len());
    let mut big = 0;
    for &m in &mods[..n] {
        let mut info = MODULEINFO { lpBaseOfDll: std::ptr::null_mut(), SizeOfImage: 0, EntryPoint: std::ptr::null_mut() };
        // SAFETY: a module of this process, a struct of its size.
        if unsafe { GetModuleInformation(proc, m, &mut info, std::mem::size_of::<MODULEINFO>() as u32) } == 0 {
            continue;
        }
        let (base, size) = (info.lpBaseOfDll as usize, info.SizeOfImage as usize);
        if size < 0x100_0000 {
            continue;
        }
        big += 1;
        if is_build(base, size) && SCALE + 4 <= size {
            return Scan::Game(base);
        }
    }
    Scan::Other(big)
}

fn read(at: usize) -> f32 {
    // SAFETY: checked usable by the caller; the game stores it as an aligned f32.
    unsafe { (at as *const f32).read_volatile() }
}

fn show(v: f32) -> String {
    if v.is_finite() { format!("{v:.3}") } else { format!("{v}") }
}

extern "system" fn main_thread(_: *mut core::ffi::c_void) -> u32 {
    log(&format!("distancia {VERSION}: loaded from {}", our_dir().display()));
    let mut settings = Settings::new();

    // The game image: the runtime maps it after loading the mods, so look again until it is there.
    let t0 = Instant::now();
    let mut said_other = false;
    let base = loop {
        match scan() {
            Scan::Game(b) => break b,
            Scan::Other(big) if big > 0 && t0.elapsed() > Duration::from_secs(120) && !said_other => {
                said_other = true;
                log("game: no module with the code of build 1.0.2.1 after 2 minutes; still looking (another build is left alone)");
            }
            _ => {}
        }
        std::thread::sleep(Duration::from_millis(500));
    };
    let at = base + SCALE;
    log(&format!("game: build 1.0.2.1 found at {base:#x} after {:.1} s; the scale is at {at:#x}", t0.elapsed().as_secs_f32()));
    if !usable(at, 4, true) {
        log("game: the scale's page is not writable; nothing is done");
        return 0;
    }

    let mut h = Holder::new(read(at));
    log(&format!("seen: {} at the start", show(h.last)));
    loop {
        settings.refresh(false);
        // SAFETY: checked writable above.
        unsafe { h.step(at, settings.want) };
        std::thread::sleep(TICK);
    }
}

/// What the game and the runtime leave in the scale, and what was put back. The first changes are logged one by one,
/// then a line a minute with the counts.
struct Holder {
    last: f32,
    lines: u32,
    changes: u32,
    puts: u32,
    minute: Instant,
}

impl Holder {
    fn new(seen: f32) -> Self {
        Holder { last: seen, lines: 0, changes: 0, puts: 0, minute: Instant::now() }
    }

    /// One look at the scale at `at`, and the hold. Returns the value left there.
    /// SAFETY: `at` is a writable, aligned f32.
    unsafe fn step(&mut self, at: usize, want: Want) -> f32 {
        let now = read(at);
        if now.to_bits() != self.last.to_bits() {
            self.changes += 1;
            if self.lines < 24 {
                self.lines += 1;
                log(&format!("seen: the scale went from {} to {} (the game or the runtime wrote it)", show(self.last), show(now)));
            }
            self.last = now;
        }
        if let Want::Hold(v) = want {
            if now.to_bits() != v.to_bits() {
                // The same width and alignment as the game's own stores.
                (at as *mut f32).write_volatile(v);
                self.puts += 1;
                if self.lines < 24 {
                    self.lines += 1;
                    log(&format!("held: {} put back over {}", show(v), show(now)));
                }
                self.last = v;
            }
        }
        if self.minute.elapsed() >= Duration::from_secs(60) {
            if self.changes > 0 || self.puts > 0 {
                log(&format!("last minute: {} changes seen, {} put back; now {}", self.changes, self.puts, show(read(at))));
            }
            self.changes = 0;
            self.puts = 0;
            self.minute = Instant::now();
        }
        read(at)
    }
}

#[no_mangle]
pub unsafe extern "system" fn DllMain(module: HMODULE, reason: u32, _: *mut core::ffi::c_void) -> BOOL {
    if reason == DLL_PROCESS_ATTACH {
        MODULE = module;
        let _ = CreateThread(std::ptr::null(), 0, Some(main_thread), std::ptr::null(), 0, std::ptr::null_mut());
    }
    TRUE
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_toml() {
        assert_eq!(parse(""), Ok(Want::Hold(DEFAULT)));
        assert_eq!(parse("distancia = 0.5"), Ok(Want::Hold(0.5)));
        assert_eq!(parse("distancia = \"1.25\" # más lejos"), Ok(Want::Hold(1.25)));
        assert_eq!(parse("; Rampa\ndistancia = 0.6\ndistancia = mirar"), Ok(Want::Watch));
        assert_eq!(parse("distancia = 0,75"), Ok(Want::Hold(0.75)));
        assert!(parse("distancia = 9").is_err());
        assert!(parse("distancia = lejos").is_err());
    }

    #[test]
    fn a_fake_image_is_found_and_held() {
        // An image of the build's size with the two sites' bytes: found as the build; the scale is held, and the
        // game's 1.0 and 0.0 are put back; with mirar nothing is written.
        let size = SCALE + 0x100;
        let mut image = vec![0u8; size];
        for (rva, bytes) in SITES {
            image[rva..rva + 8].copy_from_slice(&bytes);
        }
        let base = image.as_mut_ptr() as usize;
        assert!(is_build(base, size));
        image[SITES[0].0] = 0x90;
        assert!(!is_build(base, size));
        let at = (base + SCALE + 3) & !3;
        unsafe {
            (at as *mut f32).write(1.0);
            let mut h = Holder::new(read(at));
            assert_eq!(h.step(at, Want::Hold(0.6)), 0.6);
            (at as *mut f32).write(0.0); // the subsystem init
            assert_eq!(h.step(at, Want::Hold(0.6)), 0.6);
            (at as *mut f32).write(1.0); // the LOD start-up
            assert_eq!(h.step(at, Want::Watch), 1.0);
            assert_eq!(h.step(at, Want::Hold(0.6)), 0.6);
            assert_eq!((h.puts, h.changes), (3, 2));
        }
    }

    #[test]
    fn the_sites_point_at_the_scale() {
        // Each store is RIP-relative: its next instruction (8 bytes on) plus the displacement is the scale.
        for (rva, bytes) in SITES {
            let disp = i32::from_le_bytes([bytes[4], bytes[5], bytes[6], bytes[7]]) as i64;
            assert_eq!((rva as i64 + 8 + disp) as usize, SCALE);
        }
    }
}
