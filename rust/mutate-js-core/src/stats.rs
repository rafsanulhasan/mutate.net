//! Opt-in measurements for benchmarks: with MUTATE_STATS set, the engine prints how long each phase took and what
//! it allocated to stderr. The counting allocator costs two relaxed atomic additions per allocation.

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::time::Instant;

pub struct Counting;

static ALLOCATED: AtomicU64 = AtomicU64::new(0);
static ALLOCATIONS: AtomicU64 = AtomicU64::new(0);
static LIVE: AtomicU64 = AtomicU64::new(0);
static PEAK: AtomicU64 = AtomicU64::new(0);

fn grew(bytes: u64) {
    ALLOCATED.fetch_add(bytes, Relaxed);
    ALLOCATIONS.fetch_add(1, Relaxed);
    let live = LIVE.fetch_add(bytes, Relaxed) + bytes;
    PEAK.fetch_max(live, Relaxed);
}

// SAFETY: every call is forwarded to the system allocator unchanged; only counters are updated.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        grew(layout.size() as u64);
        unsafe { System.alloc(layout) }
    }

    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        grew(layout.size() as u64);
        unsafe { System.alloc_zeroed(layout) }
    }

    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        LIVE.fetch_sub(layout.size() as u64, Relaxed);
        unsafe { System.dealloc(ptr, layout) }
    }

    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, new_size: usize) -> *mut u8 {
        LIVE.fetch_sub(layout.size() as u64, Relaxed);
        grew(new_size as u64);
        unsafe { System.realloc(ptr, layout, new_size) }
    }
}

/// Times phases and reports them when MUTATE_STATS is set.
pub struct Stats {
    enabled: bool,
    started: Instant,
    phase: Instant,
    allocated: u64,
    allocations: u64,
}

impl Stats {
    pub fn new() -> Self {
        Self {
            enabled: std::env::var_os("MUTATE_STATS").is_some(),
            started: Instant::now(),
            phase: Instant::now(),
            allocated: ALLOCATED.load(Relaxed),
            allocations: ALLOCATIONS.load(Relaxed),
        }
    }

    /// Ends the current phase and reports it.
    pub fn phase(&mut self, name: &str) {
        let (allocated, allocations) = (ALLOCATED.load(Relaxed), ALLOCATIONS.load(Relaxed));
        if self.enabled {
            eprintln!(
                "mutate-stats phase={name} ms={:.1} allocated_bytes={} allocations={}",
                self.phase.elapsed().as_secs_f64() * 1000.0,
                allocated - self.allocated,
                allocations - self.allocations
            );
        }

        (self.phase, self.allocated, self.allocations) = (Instant::now(), allocated, allocations);
    }

    pub fn finish(&self) {
        if self.enabled {
            eprintln!(
                "mutate-stats phase=total ms={:.1} allocated_bytes={} allocations={} peak_live_bytes={}",
                self.started.elapsed().as_secs_f64() * 1000.0,
                ALLOCATED.load(Relaxed),
                ALLOCATIONS.load(Relaxed),
                PEAK.load(Relaxed)
            );
        }
    }
}
