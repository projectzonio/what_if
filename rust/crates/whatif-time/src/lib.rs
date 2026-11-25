//! Canonical world time contracts (`PE-001`, `PE-002`, `PE-003`, `INT-01`, `D-021`, `ADR-001`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §3.1 (MB:84-92), `decisions/DECISION_LOG.md` D-021.
//! Astronomical time scales and V1 ERFA + leap-second verification (`D-036`, `ADR-002`, `WI-026`)
//! live in [`leap`] and [`astro`].

pub mod astro;
pub mod leap;

/// Canonical time quantum denominator: `q = 1 / (1.44 * 10^9) s` (`PE-002`, `D-021`, `ADR-001`).
///
/// Proposal conditioned on V1 astronomical conversion vectors (`architecture/MASTER_BASELINE.md` §9).
pub const QUANTUM_PER_SECOND: i128 = 1_440_000_000;

/// Proposed canonical epoch identifier (`PE-002`, `D-021`, `ADR-001`).
///
/// Proposal conditioned on V1 astronomical conversion vectors (`architecture/MASTER_BASELINE.md` §9).
pub const EPOCH_NAME: &str = "J2000 TT";

const NANOS_NUM: i128 = 36; // 1_440_000_000 / 1_000_000_000 = 36 / 25
const NANOS_DEN: i128 = 25;

/// Arithmetic and conversion errors for canonical time (`PE-002`, `C-02`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TimeError {
    /// Checked `i128` operation overflowed; canonical time never wraps.
    Overflow,
    /// Step frequency does not divide `QUANTUM_PER_SECOND` evenly or is zero.
    InvalidFrequency,
}

/// Explicit rounding mode for non-exact conversions such as nanoseconds (`PE-002`, `R1`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RoundingMode {
    Floor,
    Trunc,
    Ceil,
    HalfAwayFromZero,
}

/// Canonical logical world instant on a branch timeline (`PE-001`, `PE-002`, `ADR-001`, MB §3.1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct WorldInstant(i128);

/// Duration in canonical time quanta (`PE-002`, MB §3.1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct WorldDuration(i128);

impl WorldInstant {
    /// Canonical epoch origin (`J2000 TT` = `0`, `PE-002`, `D-021`).
    pub const EPOCH: Self = Self(0);

    #[inline]
    pub const fn from_quanta(quanta: i128) -> Self {
        Self(quanta)
    }

    #[inline]
    pub const fn quanta(self) -> i128 {
        self.0
    }

    /// Splits the signed `i128` into `(hi, lo)` for C ABI / P/Invoke transport (`PE-002`, WI-011).
    #[inline]
    pub const fn to_hi_lo(self) -> (i64, u64) {
        ((self.0 >> 64) as i64, self.0 as u64)
    }

    /// Reconstructs a `WorldInstant` from `(hi, lo)` C ABI parts (`PE-002`, WI-011).
    #[inline]
    pub const fn from_hi_lo(hi: i64, lo: u64) -> Self {
        Self(((hi as i128) << 64) | (lo as i128))
    }

    pub fn checked_add(self, delta: WorldDuration) -> Result<Self, TimeError> {
        self.0.checked_add(delta.0).map(Self).ok_or(TimeError::Overflow)
    }

    pub fn checked_sub(self, delta: WorldDuration) -> Result<Self, TimeError> {
        self.0.checked_sub(delta.0).map(Self).ok_or(TimeError::Overflow)
    }

    pub fn checked_duration_since(self, earlier: Self) -> Result<WorldDuration, TimeError> {
        self.0
            .checked_sub(earlier.0)
            .map(WorldDuration)
            .ok_or(TimeError::Overflow)
    }

    pub fn from_nanos(nanos: i128, mode: RoundingMode) -> Result<Self, TimeError> {
        scale_div_round(nanos, NANOS_NUM, NANOS_DEN, mode).map(Self)
    }

    pub fn to_nanos(self, mode: RoundingMode) -> Result<i128, TimeError> {
        scale_div_round(self.0, NANOS_DEN, NANOS_NUM, mode)
    }
}

impl WorldDuration {
    pub const ZERO: Self = Self(0);

    #[inline]
    pub const fn from_quanta(quanta: i128) -> Self {
        Self(quanta)
    }

    #[inline]
    pub const fn quanta(self) -> i128 {
        self.0
    }

    pub fn checked_add(self, rhs: Self) -> Result<Self, TimeError> {
        self.0.checked_add(rhs.0).map(Self).ok_or(TimeError::Overflow)
    }

    pub fn checked_sub(self, rhs: Self) -> Result<Self, TimeError> {
        self.0.checked_sub(rhs.0).map(Self).ok_or(TimeError::Overflow)
    }

    pub fn checked_mul(self, factor: i128) -> Result<Self, TimeError> {
        self.0.checked_mul(factor).map(Self).ok_or(TimeError::Overflow)
    }

    /// Exact step duration for frequencies dividing `QUANTUM_PER_SECOND` (e.g. 50, 60, 90, 120, 144, 240 Hz).
    pub fn from_hz_step(hz: u64) -> Result<Self, TimeError> {
        if hz == 0 {
            return Err(TimeError::InvalidFrequency);
        }
        let hz_i128 = i128::from(hz);
        if QUANTUM_PER_SECOND % hz_i128 != 0 {
            return Err(TimeError::InvalidFrequency);
        }
        Ok(Self(QUANTUM_PER_SECOND / hz_i128))
    }

    /// Exact duration for integer milliseconds (`1 ms = 1_440_000` quanta, `D-021`).
    pub fn from_millis(millis: i128) -> Result<Self, TimeError> {
        millis
            .checked_mul(QUANTUM_PER_SECOND / 1_000)
            .map(Self)
            .ok_or(TimeError::Overflow)
    }

    pub fn from_nanos(nanos: i128, mode: RoundingMode) -> Result<Self, TimeError> {
        scale_div_round(nanos, NANOS_NUM, NANOS_DEN, mode).map(Self)
    }

    pub fn to_nanos(self, mode: RoundingMode) -> Result<i128, TimeError> {
        scale_div_round(self.0, NANOS_DEN, NANOS_NUM, mode)
    }
}

fn scale_div_round(
    value: i128,
    num: i128,
    den: i128,
    mode: RoundingMode,
) -> Result<i128, TimeError> {
    let prod = value.checked_mul(num).ok_or(TimeError::Overflow)?;
    let q = prod / den;
    let r = prod % den;
    if r == 0 {
        return Ok(q);
    }
    let adj = match mode {
        RoundingMode::Trunc => 0,
        RoundingMode::Floor => {
            if r < 0 { -1 } else { 0 }
        }
        RoundingMode::Ceil => {
            if r > 0 { 1 } else { 0 }
        }
        RoundingMode::HalfAwayFromZero => {
            if r.abs() * 2 >= den {
                if r > 0 { 1 } else { -1 }
            } else {
                0
            }
        }
    };
    q.checked_add(adj).ok_or(TimeError::Overflow)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn standard_rates_and_millis_are_exact_quanta() {
        for (hz, expected) in [
            (50, 28_800_000),
            (60, 24_000_000),
            (90, 16_000_000),
            (120, 12_000_000),
            (144, 10_000_000),
            (240, 6_000_000),
        ] {
            let step = WorldDuration::from_hz_step(hz).expect("exact rate");
            assert_eq!(step.quanta(), expected);
            assert_eq!(step.checked_mul(i128::from(hz)).unwrap().quanta(), QUANTUM_PER_SECOND);
        }
        assert_eq!(WorldDuration::from_millis(1).unwrap().quanta(), 1_440_000);
        assert_eq!(WorldDuration::from_hz_step(7), Err(TimeError::InvalidFrequency));
        assert_eq!(WorldDuration::from_hz_step(0), Err(TimeError::InvalidFrequency));
    }

    #[test]
    fn nanos_conversion_requires_explicit_rounding() {
        assert_eq!(WorldInstant::from_nanos(1, RoundingMode::Floor).unwrap().quanta(), 1);
        assert_eq!(WorldInstant::from_nanos(1, RoundingMode::Ceil).unwrap().quanta(), 2);
        assert_eq!(
            WorldInstant::from_nanos(1, RoundingMode::HalfAwayFromZero).unwrap().quanta(),
            1
        );
        assert_eq!(
            WorldInstant::from_nanos(2, RoundingMode::HalfAwayFromZero).unwrap().quanta(),
            3
        );
        assert_eq!(
            WorldInstant::from_nanos(-1, RoundingMode::Floor).unwrap().quanta(),
            -2
        );
        assert_eq!(
            WorldInstant::from_nanos(-1, RoundingMode::Trunc).unwrap().quanta(),
            -1
        );
        assert_eq!(WorldInstant::from_quanta(36).to_nanos(RoundingMode::Trunc).unwrap(), 25);
    }

    #[test]
    fn checked_arithmetic_returns_overflow_never_wraps() {
        let max = WorldInstant::from_quanta(i128::MAX);
        let min = WorldInstant::from_quanta(i128::MIN);
        assert_eq!(max.checked_add(WorldDuration::from_quanta(1)), Err(TimeError::Overflow));
        assert_eq!(min.checked_sub(WorldDuration::from_quanta(1)), Err(TimeError::Overflow));
        assert_eq!(max.checked_duration_since(min), Err(TimeError::Overflow));
    }

    #[test]
    fn hi_lo_roundtrip_preserves_carry_and_sign() {
        let carried = WorldInstant::from_hi_lo(5, u64::MAX)
            .checked_add(WorldDuration::from_quanta(1))
            .unwrap();
        assert_eq!(carried.to_hi_lo(), (6, 0));

        for val in [i128::MIN, -1, 0, 1, i128::MAX] {
            let inst = WorldInstant::from_quanta(val);
            let (hi, lo) = inst.to_hi_lo();
            assert_eq!(WorldInstant::from_hi_lo(hi, lo), inst);
        }
    }
}
