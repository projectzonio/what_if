//! Astronomical time scales (`TT`, `TAI`, `UTC`, `TCG`, `TCB`, `TDB`, `UT1`) in exact `i128`
//! quantum arithmetic (`WI-026`, `D-021`, `D-036`, `D-037`, `ADR-001`, `ADR-002`).
//!
//! Each scale wraps `i128` quanta (`q = 1 / 1_440_000_000 s`) from JD 2451545.0 in that same
//! scale; distinct types prevent accidental scale mixing (`research/gpt/gpt01.md:748`).

use crate::leap::{DAY_QUANTA, LeapError, LeapTable, LeapValidity};
use crate::{QUANTUM_PER_SECOND, TimeError, WorldDuration, WorldInstant};

/// `TT - TAI = 32.184 s` in quanta (`ERFA_TTMTAI = 32.184`).
pub const TT_MINUS_TAI_QUANTA: i128 = 46_344_960_000;

/// Epoch `1977-01-01 00:00:32.184` (where `TT = TCG`) in quanta from J2000.0 (`ERFA_DJM77 = 43144.0`).
pub const T77_QUANTA: i128 = -1_045_156_561_655_040_000;

/// IAU 2000 `L_G` numerator (`ERFA_ELG = 6.969290134e-10`).
pub const L_G_NUM: i128 = 6_969_290_134;

/// IAU 2000 `L_G` denominator (`10^19`).
pub const L_G_DEN: i128 = 10_000_000_000_000_000_000;

/// IAU 2006 `L_B` numerator (`ERFA_ELB = 1.550519768e-8`).
pub const L_B_NUM: i128 = 1_550_519_768;

/// IAU 2006 `L_B` denominator (`10^17`).
pub const L_B_DEN: i128 = 100_000_000_000_000_000;

/// IAU 2006 `TDB0 = -6.55e-5 s` in quanta (`ERFA_TDB0`).
pub const TDB0_QUANTA: i128 = -94_320;

/// Errors returned by astronomical time-scale conversions.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AstroError {
    Overflow,
    Leap(LeapError),
    AmbiguousUt1,
}

impl From<TimeError> for AstroError {
    fn from(err: TimeError) -> Self {
        match err {
            TimeError::Overflow | TimeError::InvalidFrequency => Self::Overflow,
        }
    }
}

impl From<LeapError> for AstroError {
    fn from(err: LeapError) -> Self {
        match err {
            LeapError::Overflow => Self::Overflow,
            other => Self::Leap(other),
        }
    }
}

macro_rules! define_scale {
    ($name:ident, $doc:expr) => {
        #[doc = $doc]
        #[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
        pub struct $name(i128);

        impl $name {
            pub const EPOCH: Self = Self(0);

            #[inline]
            pub const fn from_quanta(quanta: i128) -> Self {
                Self(quanta)
            }

            #[inline]
            pub const fn quanta(self) -> i128 {
                self.0
            }

            pub fn checked_add(self, delta: WorldDuration) -> Result<Self, AstroError> {
                self.0
                    .checked_add(delta.quanta())
                    .map(Self)
                    .ok_or(AstroError::Overflow)
            }

            pub fn checked_sub(self, delta: WorldDuration) -> Result<Self, AstroError> {
                self.0
                    .checked_sub(delta.quanta())
                    .map(Self)
                    .ok_or(AstroError::Overflow)
            }

            pub fn checked_duration_since(
                self,
                earlier: Self,
            ) -> Result<WorldDuration, AstroError> {
                self.0
                    .checked_sub(earlier.0)
                    .map(WorldDuration::from_quanta)
                    .ok_or(AstroError::Overflow)
            }
        }
    };
}

define_scale!(Tt, "Terrestrial Time (TT), quanta from JD 2451545.0 TT.");
define_scale!(
    Tai,
    "International Atomic Time (TAI), quanta from JD 2451545.0 TAI."
);
define_scale!(
    Tcg,
    "Geocentric Coordinate Time (TCG), quanta from JD 2451545.0 TCG."
);
define_scale!(
    Tcb,
    "Barycentric Coordinate Time (TCB), quanta from JD 2451545.0 TCB."
);
define_scale!(
    Tdb,
    "Barycentric Dynamical Time (TDB), quanta from JD 2451545.0 TDB."
);
define_scale!(Ut1, "Universal Time 1 (UT1), quanta from JD 2451545.0 UT1.");

/// Civil UTC instant represented as Modified Julian Day and quanta within that UTC day.
///
/// On a positive leap-second day, `quanta_of_day` may reach `[86400 * Q, 86401 * Q)` (`23:59:60.x`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct Utc {
    pub mjd: i64,
    pub quanta_of_day: i128,
}

/// Optional per-world mapping between canonical `WorldInstant` and `Tt` (`M_W`, `gpt01.md:752-760`).
///
/// Fictional worlds without terrestrial correspondence simply have no `AstroMapping` (`D-037`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AstroMapping {
    pub tt_at_epoch: Tt,
}

impl AstroMapping {
    /// Identity mapping where `WorldInstant::EPOCH` (`0`) corresponds to `J2000 TT` (`0`).
    pub const J2000_TT: Self = Self {
        tt_at_epoch: Tt::EPOCH,
    };

    pub fn to_tt(self, instant: WorldInstant) -> Result<Tt, AstroError> {
        self.tt_at_epoch
            .checked_add(WorldDuration::from_quanta(instant.quanta()))
    }

    pub fn from_tt(self, tt: Tt) -> Result<WorldInstant, AstroError> {
        let delta = tt.checked_duration_since(self.tt_at_epoch)?;
        Ok(WorldInstant::from_quanta(delta.quanta()))
    }
}

impl Tai {
    pub fn to_tt(self) -> Result<Tt, AstroError> {
        self.0
            .checked_add(TT_MINUS_TAI_QUANTA)
            .map(Tt)
            .ok_or(AstroError::Overflow)
    }

    pub fn to_utc(self, table: &LeapTable) -> Result<(Utc, LeapValidity), AstroError> {
        let (mjd, quanta_of_day, validity) = table.tai_to_utc_parts(self.0)?;
        Ok((Utc { mjd, quanta_of_day }, validity))
    }

    /// Converts TAI to UT1 given `dta = UT1 - TAI` (matches ERFA `eraTaiut1`).
    pub fn to_ut1(self, dta: WorldDuration) -> Result<Ut1, AstroError> {
        self.0
            .checked_add(dta.quanta())
            .map(Ut1)
            .ok_or(AstroError::Overflow)
    }
}

impl Tt {
    pub fn to_tai(self) -> Result<Tai, AstroError> {
        self.0
            .checked_sub(TT_MINUS_TAI_QUANTA)
            .map(Tai)
            .ok_or(AstroError::Overflow)
    }

    /// Converts TT to TCG: `TCG = TT + (L_G / (1 - L_G)) * (TT - T77)`, rounded once (`HalfAwayFromZero`).
    pub fn to_tcg(self) -> Result<Tcg, AstroError> {
        let dt = self.0.checked_sub(T77_QUANTA).ok_or(AstroError::Overflow)?;
        let num = dt.checked_mul(L_G_NUM).ok_or(AstroError::Overflow)?;
        let den = L_G_DEN - L_G_NUM;
        add_frac_round_half_away(self.0, num, den).map(Tcg)
    }

    /// Converts TT to TDB given `dtr = TDB - TT` (matches ERFA `eraTttdb`).
    pub fn to_tdb(self, dtr: WorldDuration) -> Result<Tdb, AstroError> {
        self.0
            .checked_add(dtr.quanta())
            .map(Tdb)
            .ok_or(AstroError::Overflow)
    }

    /// Converts TT to UT1 given `dt = TT - UT1` (matches ERFA `eraTtut1`).
    pub fn to_ut1(self, dt: WorldDuration) -> Result<Ut1, AstroError> {
        self.0
            .checked_sub(dt.quanta())
            .map(Ut1)
            .ok_or(AstroError::Overflow)
    }
}

impl Tcg {
    /// Converts TCG to TT: `TT = TCG - L_G * (TCG - T77)`, rounded once (`HalfAwayFromZero`).
    pub fn to_tt(self) -> Result<Tt, AstroError> {
        let dt = self.0.checked_sub(T77_QUANTA).ok_or(AstroError::Overflow)?;
        let num = dt
            .checked_mul(L_G_NUM)
            .ok_or(AstroError::Overflow)?
            .checked_neg()
            .ok_or(AstroError::Overflow)?;
        add_frac_round_half_away(self.0, num, L_G_DEN).map(Tt)
    }
}

impl Tdb {
    /// Converts TDB to TCB: `TCB = (TDB - TDB0) + (L_B / (1 - L_B)) * (TDB - TDB0 - T77)`, rounded once (`HalfAwayFromZero`).
    pub fn to_tcb(self) -> Result<Tcb, AstroError> {
        let base = self
            .0
            .checked_sub(TDB0_QUANTA)
            .ok_or(AstroError::Overflow)?;
        let dt = base.checked_sub(T77_QUANTA).ok_or(AstroError::Overflow)?;
        let num = dt.checked_mul(L_B_NUM).ok_or(AstroError::Overflow)?;
        let den = L_B_DEN - L_B_NUM;
        add_frac_round_half_away(base, num, den).map(Tcb)
    }

    /// Converts TDB to TT given `dtr = TDB - TT` (matches ERFA `eraTdbtt`).
    pub fn to_tt(self, dtr: WorldDuration) -> Result<Tt, AstroError> {
        self.0
            .checked_sub(dtr.quanta())
            .map(Tt)
            .ok_or(AstroError::Overflow)
    }
}

impl Tcb {
    /// Converts TCB to TDB: `TDB = TCB - L_B * (TCB - T77) + TDB0`, rounded once (`HalfAwayFromZero`).
    pub fn to_tdb(self) -> Result<Tdb, AstroError> {
        let base = self
            .0
            .checked_add(TDB0_QUANTA)
            .ok_or(AstroError::Overflow)?;
        let dt = self.0.checked_sub(T77_QUANTA).ok_or(AstroError::Overflow)?;
        let num = dt
            .checked_mul(L_B_NUM)
            .ok_or(AstroError::Overflow)?
            .checked_neg()
            .ok_or(AstroError::Overflow)?;
        add_frac_round_half_away(base, num, L_B_DEN).map(Tdb)
    }
}

impl Utc {
    /// Validates and constructs a `Utc` instant against `table`.
    pub fn new(
        mjd: i64,
        quanta_of_day: i128,
        table: &LeapTable,
    ) -> Result<(Self, LeapValidity), AstroError> {
        let day_len_sec = table.day_length_seconds(mjd)?;
        let day_len_quanta = (day_len_sec as i128)
            .checked_mul(QUANTUM_PER_SECOND)
            .ok_or(AstroError::Overflow)?;
        if quanta_of_day < 0 || quanta_of_day >= day_len_quanta {
            return Err(AstroError::Leap(LeapError::InvalidUtcSecond));
        }
        let (_, validity) = table.dtai_at_mjd(mjd)?;
        Ok((Self { mjd, quanta_of_day }, validity))
    }

    pub fn to_tai(self, table: &LeapTable) -> Result<(Tai, LeapValidity), AstroError> {
        let (tai_q, validity) = table.utc_parts_to_tai(self.mjd, self.quanta_of_day)?;
        Ok((Tai(tai_q), validity))
    }

    /// Converts UTC to UT1 given `dut1 = UT1 - UTC` (matches ERFA `eraUtcut1`).
    pub fn to_ut1(
        self,
        dut1: WorldDuration,
        table: &LeapTable,
    ) -> Result<(Ut1, LeapValidity), AstroError> {
        let (dtai_sec, validity) = table.dtai_at_mjd(self.mjd)?;
        let (tai, _) = self.to_tai(table)?;
        let dtai_quanta = (dtai_sec as i128)
            .checked_mul(QUANTUM_PER_SECOND)
            .ok_or(AstroError::Overflow)?;
        let dta = WorldDuration::from_quanta(
            dut1.quanta()
                .checked_sub(dtai_quanta)
                .ok_or(AstroError::Overflow)?,
        );
        let ut1 = tai.to_ut1(dta)?;
        Ok((ut1, validity))
    }
}

impl Ut1 {
    /// Converts UT1 to TAI given `dta = UT1 - TAI` (matches ERFA `eraUt1tai`).
    pub fn to_tai(self, dta: WorldDuration) -> Result<Tai, AstroError> {
        self.0
            .checked_sub(dta.quanta())
            .map(Tai)
            .ok_or(AstroError::Overflow)
    }

    /// Converts UT1 to TT given `dt = TT - UT1` (matches ERFA `eraUt1tt`).
    pub fn to_tt(self, dt: WorldDuration) -> Result<Tt, AstroError> {
        self.0
            .checked_add(dt.quanta())
            .map(Tt)
            .ok_or(AstroError::Overflow)
    }

    /// Converts UT1 to UTC given `dut1 = UT1 - UTC` (matches ERFA `eraUt1utc`).
    ///
    /// Note: around a positive leap second, the inserted second (`23:59:60.x`) and the first
    /// second after insertion (`00:00:00.x` of the next day) map to the same `UT1` for a given
    /// `dut1` and are indistinguishable; this method returns `Err(AstroError::AmbiguousUt1)`.
    /// In the skipped second (`23:59:59.x`) of a negative leap-second day, this method returns
    /// `Err(AstroError::Leap(LeapError::InvalidUtcSecond))`.
    /// The unambiguous path is [`Ut1::to_tai`] with `dta = UT1 - TAI` followed by [`Tai::to_utc`].
    pub fn to_utc(
        self,
        dut1: WorldDuration,
        table: &LeapTable,
    ) -> Result<(Utc, LeapValidity), AstroError> {
        let approx_utc_q = self
            .0
            .checked_sub(dut1.quanta())
            .ok_or(AstroError::Overflow)?;
        let approx_since_j2000_midnight = approx_utc_q
            .checked_add(crate::leap::HALF_DAY_QUANTA)
            .ok_or(AstroError::Overflow)?;
        let approx_days = approx_since_j2000_midnight.div_euclid(DAY_QUANTA);
        let approx_mjd = (crate::leap::J2000_MIDNIGHT_MJD as i128)
            .checked_add(approx_days)
            .and_then(|v| i64::try_from(v).ok())
            .ok_or(AstroError::Overflow)?;

        let (dtai_approx, _) = table.dtai_at_mjd(approx_mjd)?;

        let mut candidates = [Some(dtai_approx), None];
        if let Some(prev_mjd) = approx_mjd.checked_sub(1)
            && prev_mjd >= crate::leap::FIRST_LEAP_MJD
        {
            let (dtai_prev, _) = table.dtai_at_mjd(prev_mjd)?;
            if dtai_prev != dtai_approx {
                candidates[1] = Some(dtai_prev);
            }
        }

        let mut valid: Option<(Utc, LeapValidity)> = None;
        let mut last_err: Option<AstroError> = None;

        for dtai_sec in candidates.into_iter().flatten() {
            let dtai_quanta = (dtai_sec as i128)
                .checked_mul(QUANTUM_PER_SECOND)
                .ok_or(AstroError::Overflow)?;
            let dta = WorldDuration::from_quanta(
                dut1.quanta()
                    .checked_sub(dtai_quanta)
                    .ok_or(AstroError::Overflow)?,
            );
            let tai = self.to_tai(dta)?;
            match tai.to_utc(table) {
                Ok((utc, validity)) => {
                    let (utc_dtai, _) = table.dtai_at_mjd(utc.mjd)?;
                    if utc_dtai == dtai_sec {
                        if valid.is_some() {
                            return Err(AstroError::AmbiguousUt1);
                        }
                        valid = Some((utc, validity));
                    }
                }
                Err(AstroError::Overflow) => return Err(AstroError::Overflow),
                Err(err) => last_err = Some(err),
            }
        }

        match valid {
            Some(res) => Ok(res),
            None => Err(last_err.unwrap_or(AstroError::Leap(LeapError::InvalidUtcSecond))),
        }
    }
}

/// Computes `base + num / den` (`den > 0`), rounded once at the end with `HalfAwayFromZero`.
fn add_frac_round_half_away(base: i128, num: i128, den: i128) -> Result<i128, AstroError> {
    let q = num.div_euclid(den);
    let r = num.rem_euclid(den);
    let int_part = base.checked_add(q).ok_or(AstroError::Overflow)?;
    if r == 0 {
        return Ok(int_part);
    }
    let two_r = r.checked_mul(2).ok_or(AstroError::Overflow)?;
    let adj = if int_part >= 0 {
        if two_r >= den { 1 } else { 0 }
    } else if two_r > den {
        1
    } else {
        0
    };
    int_part.checked_add(adj).ok_or(AstroError::Overflow)
}
