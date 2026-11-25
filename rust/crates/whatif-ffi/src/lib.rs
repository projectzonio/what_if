//! C ABI bridge (`cdylib`) for `WorldInstant` P/Invoke interop with Unity Mono (`PE-002`, `D-021`, `ADR-001`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §3.1 (MB:84-92), `agent_pool/shared/briefs/WI-011.md`.

use whatif_time::{QUANTUM_PER_SECOND, WorldDuration, WorldInstant};

/// FFI status: operation succeeded.
pub const WHATIF_OK: i32 = 0;
/// FFI status: null output pointer passed across C ABI.
pub const WHATIF_ERR_NULL_PTR: i32 = 1;
/// FFI status: checked `i128` arithmetic overflowed.
pub const WHATIF_ERR_OVERFLOW: i32 = 2;

/// Returns `QUANTUM_PER_SECOND` (`1_440_000_000`) (`PE-002`, `D-021`).
#[unsafe(no_mangle)]
pub extern "C" fn whatif_time_quantum_per_second() -> u64 {
    QUANTUM_PER_SECOND as u64
}

/// Round-trips a `WorldInstant` (`i128`) encoded as `(hi, lo)` across C ABI (`PE-002`).
///
/// # Safety
/// `out_hi` and `out_lo` must be valid, non-null, aligned writable pointers (null returns `WHATIF_ERR_NULL_PTR`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn whatif_world_instant_roundtrip(
    hi: i64,
    lo: u64,
    out_hi: *mut i64,
    out_lo: *mut u64,
) -> i32 {
    if out_hi.is_null() || out_lo.is_null() {
        return WHATIF_ERR_NULL_PTR;
    }
    let instant = WorldInstant::from_hi_lo(hi, lo);
    let (r_hi, r_lo) = instant.to_hi_lo();
    unsafe {
        out_hi.write(r_hi);
        out_lo.write(r_lo);
    }
    WHATIF_OK
}

/// Checked addition of `WorldInstant` `(hi, lo)` and `WorldDuration` `(delta_hi, delta_lo)` (`PE-002`).
///
/// # Safety
/// `out_hi` and `out_lo` must be valid, non-null, aligned writable pointers (null returns `WHATIF_ERR_NULL_PTR`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn whatif_world_instant_add_quanta(
    hi: i64,
    lo: u64,
    delta_hi: i64,
    delta_lo: u64,
    out_hi: *mut i64,
    out_lo: *mut u64,
) -> i32 {
    if out_hi.is_null() || out_lo.is_null() {
        return WHATIF_ERR_NULL_PTR;
    }
    let instant = WorldInstant::from_hi_lo(hi, lo);
    let delta = WorldDuration::from_quanta(WorldInstant::from_hi_lo(delta_hi, delta_lo).quanta());
    match instant.checked_add(delta) {
        Ok(res) => {
            let (r_hi, r_lo) = res.to_hi_lo();
            unsafe {
                out_hi.write(r_hi);
                out_lo.write(r_lo);
            }
            WHATIF_OK
        }
        Err(_) => WHATIF_ERR_OVERFLOW,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ffi_handles_null_carry_and_overflow() {
        let mut hi = 0_i64;
        let mut lo = 0_u64;
        unsafe {
            assert_eq!(
                whatif_world_instant_roundtrip(0, 0, std::ptr::null_mut(), &mut lo),
                WHATIF_ERR_NULL_PTR
            );
            assert_eq!(whatif_world_instant_roundtrip(-7, 42, &mut hi, &mut lo), WHATIF_OK);
            assert_eq!((hi, lo), (-7, 42));

            assert_eq!(
                whatif_world_instant_add_quanta(5, u64::MAX, 0, 1, &mut hi, &mut lo),
                WHATIF_OK
            );
            assert_eq!((hi, lo), (6, 0));

            assert_eq!(
                whatif_world_instant_add_quanta(i64::MAX, u64::MAX, 0, 1, &mut hi, &mut lo),
                WHATIF_ERR_OVERFLOW
            );
        }
    }
}
