//! IANA `leap-seconds.list` parser and TAI <-> UTC lookup (`WI-026`, `D-036`, `ADR-002`).

use std::sync::OnceLock;

use crate::QUANTUM_PER_SECOND;

/// MJD of 1972-01-01 (first entry in `leap-seconds.list`).
pub const FIRST_LEAP_MJD: i64 = 41_317;

/// Offset between NTP day count (`X / 86400`) and Modified Julian Day: `MJD = X / 86400 + 15020`.
pub const NTP_MJD_OFFSET: i64 = 15_020;

/// Nominal SI seconds per UTC day (non-leap day).
pub const SECONDS_PER_DAY: i64 = 86_400;

/// MJD of 2000-01-01 00:00:00 (J2000.0 is JD 2451545.0 = MJD 51544.5).
pub const J2000_MIDNIGHT_MJD: i64 = 51_544;

/// Quanta in a nominal 86,400-second day.
pub const DAY_QUANTA: i128 = (SECONDS_PER_DAY as i128) * QUANTUM_PER_SECOND;

/// Half-day in quanta (J2000.0 is at 12:00:00, so MJD 51544.0 is -43,200 s from J2000.0).
pub const HALF_DAY_QUANTA: i128 = (SECONDS_PER_DAY as i128 / 2) * QUANTUM_PER_SECOND;

/// Validity status of a leap-second lookup relative to the table's `#@` expiration date.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LeapValidity {
    /// Date is within `[1972-01-01, expiry_mjd)`.
    Known,
    /// Date is at or beyond the table's `#@` expiration timestamp; value is extrapolated from the last entry.
    BeyondExpiry,
}

/// Errors from parsing or querying `LeapTable`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LeapError {
    /// Malformed line, unparseable integer, or invalid DTAI step (must be ±1) in `leap-seconds.list`.
    InvalidFormat,
    /// Missing required `#$` or `#@` metadata header.
    MissingHeader,
    /// NTP timestamps are not strictly increasing or do not align to whole UTC days.
    NonMonotonic,
    /// Query date is before 1972-01-01 (`MJD < 41317`).
    Before1972,
    /// `quanta_of_day` is negative or `>= day_length_seconds * QUANTUM_PER_SECOND`.
    InvalidUtcSecond,
    /// Checked `i128` / `i64` arithmetic overflowed.
    Overflow,
}

/// A single entry in `leap-seconds.list`: starting at `00:00:00 UTC` on `mjd`, `TAI - UTC = dtai_seconds`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct LeapEntry {
    pub mjd: i64,
    pub dtai_seconds: i64,
    /// TAI instant (quanta from J2000.0 TAI) at `mjd 00:00:00 UTC`.
    pub tai_start_quanta: i128,
}

/// Parsed IANA `leap-seconds.list` table.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct LeapTable {
    entries: Vec<LeapEntry>,
    last_update_ntp: u64,
    expiry_ntp: u64,
    expiry_mjd: i64,
}

static BUNDLED_TABLE: OnceLock<LeapTable> = OnceLock::new();

impl LeapTable {
    /// Returns the bundled IANA `leap-seconds.list` table embedded at compile time.
    pub fn bundled() -> &'static Self {
        BUNDLED_TABLE.get_or_init(|| {
            Self::parse(include_str!("../data/leap-seconds.list"))
                .expect("bundled leap-seconds.list must be valid")
        })
    }

    /// Parses a `leap-seconds.list` document, checking format and strict monotonicity.
    ///
    /// Note: `#h` SHA-1 verification is performed by `tools/gen_v1_vectors.py` to avoid adding a crypto crate.
    pub fn parse(input: &str) -> Result<Self, LeapError> {
        let mut last_update_ntp: Option<u64> = None;
        let mut expiry_ntp: Option<u64> = None;
        let mut entries: Vec<LeapEntry> = Vec::new();
        let mut prev_ntp: Option<u64> = None;

        for raw_line in input.lines() {
            let line = raw_line.trim();
            if line.is_empty() {
                continue;
            }
            if let Some(rest) = line.strip_prefix("#$") {
                let val = rest
                    .trim()
                    .parse::<u64>()
                    .map_err(|_| LeapError::InvalidFormat)?;
                last_update_ntp = Some(val);
                continue;
            }
            if let Some(rest) = line.strip_prefix("#@") {
                let val = rest
                    .trim()
                    .parse::<u64>()
                    .map_err(|_| LeapError::InvalidFormat)?;
                expiry_ntp = Some(val);
                continue;
            }
            if line.starts_with('#') {
                continue;
            }

            let data_part = line.split('#').next().unwrap_or("");
            let mut parts = data_part.split_whitespace();
            let ntp_str = parts.next().ok_or(LeapError::InvalidFormat)?;
            let dtai_str = parts.next().ok_or(LeapError::InvalidFormat)?;
            if parts.next().is_some() {
                return Err(LeapError::InvalidFormat);
            }

            let ntp = ntp_str
                .parse::<u64>()
                .map_err(|_| LeapError::InvalidFormat)?;
            let dtai_seconds = dtai_str
                .parse::<i64>()
                .map_err(|_| LeapError::InvalidFormat)?;

            if ntp % (SECONDS_PER_DAY as u64) != 0 {
                return Err(LeapError::NonMonotonic);
            }
            if let Some(prev) = prev_ntp
                && ntp <= prev
            {
                return Err(LeapError::NonMonotonic);
            }
            prev_ntp = Some(ntp);

            let mjd = ntp_to_mjd(ntp)?;
            if let Some(prev_entry) = entries.last() {
                let delta = i128::from(dtai_seconds) - i128::from(prev_entry.dtai_seconds);
                if delta != 1 && delta != -1 {
                    return Err(LeapError::InvalidFormat);
                }
            }
            let tai_start_quanta = mjd_utc_midnight_to_tai_quanta(mjd, dtai_seconds)?;
            entries.push(LeapEntry {
                mjd,
                dtai_seconds,
                tai_start_quanta,
            });
        }

        let last_update_ntp = last_update_ntp.ok_or(LeapError::MissingHeader)?;
        let expiry_ntp = expiry_ntp.ok_or(LeapError::MissingHeader)?;
        if entries.is_empty() || entries[0].mjd != FIRST_LEAP_MJD {
            return Err(LeapError::InvalidFormat);
        }
        let expiry_mjd = ntp_to_mjd(expiry_ntp)?;

        Ok(Self {
            entries,
            last_update_ntp,
            expiry_ntp,
            expiry_mjd,
        })
    }

    pub fn entries(&self) -> &[LeapEntry] {
        &self.entries
    }

    pub fn last_update_ntp(&self) -> u64 {
        self.last_update_ntp
    }

    pub fn expiry_ntp(&self) -> u64 {
        self.expiry_ntp
    }

    pub fn expiry_mjd(&self) -> i64 {
        self.expiry_mjd
    }

    /// Returns `(dtai_seconds, validity)` for the UTC day `mjd`.
    pub fn dtai_at_mjd(&self, mjd: i64) -> Result<(i64, LeapValidity), LeapError> {
        let idx = self.entry_index_for_mjd(mjd)?;
        let validity = self.validity_for_mjd(mjd);
        Ok((self.entries[idx].dtai_seconds, validity))
    }

    /// Returns the length of UTC day `mjd` in SI seconds (86,400 normally, 86,401 on a positive
    /// leap-second day, 86,399 on a negative leap-second day).
    pub fn day_length_seconds(&self, mjd: i64) -> Result<i64, LeapError> {
        let idx = self.entry_index_for_mjd(mjd)?;
        if let Some(next) = self.entries.get(idx + 1)
            && next.mjd == mjd.checked_add(1).ok_or(LeapError::Overflow)?
        {
            let delta = next
                .dtai_seconds
                .checked_sub(self.entries[idx].dtai_seconds)
                .ok_or(LeapError::Overflow)?;
            return SECONDS_PER_DAY
                .checked_add(delta)
                .ok_or(LeapError::Overflow);
        }
        Ok(SECONDS_PER_DAY)
    }

    /// Converts `(mjd, quanta_of_day)` in UTC to `(tai_quanta, validity)`.
    pub fn utc_parts_to_tai(
        &self,
        mjd: i64,
        quanta_of_day: i128,
    ) -> Result<(i128, LeapValidity), LeapError> {
        let day_len_sec = self.day_length_seconds(mjd)?;
        let day_len_quanta = (day_len_sec as i128)
            .checked_mul(QUANTUM_PER_SECOND)
            .ok_or(LeapError::Overflow)?;
        if quanta_of_day < 0 || quanta_of_day >= day_len_quanta {
            return Err(LeapError::InvalidUtcSecond);
        }
        let (dtai, validity) = self.dtai_at_mjd(mjd)?;
        let midnight_tai = mjd_utc_midnight_to_tai_quanta(mjd, dtai)?;
        let tai = midnight_tai
            .checked_add(quanta_of_day)
            .ok_or(LeapError::Overflow)?;
        Ok((tai, validity))
    }

    /// Converts `tai_quanta` (from J2000.0 TAI) to `(mjd, quanta_of_day, validity)` in UTC.
    pub fn tai_to_utc_parts(
        &self,
        tai_quanta: i128,
    ) -> Result<(i64, i128, LeapValidity), LeapError> {
        if tai_quanta < self.entries[0].tai_start_quanta {
            return Err(LeapError::Before1972);
        }
        let idx = match self
            .entries
            .binary_search_by_key(&tai_quanta, |e| e.tai_start_quanta)
        {
            Ok(i) => i,
            Err(i) => i - 1,
        };
        let entry = &self.entries[idx];
        let since_entry = tai_quanta
            .checked_sub(entry.tai_start_quanta)
            .ok_or(LeapError::Overflow)?;
        let days_since = since_entry / DAY_QUANTA;
        let rem_quanta = since_entry % DAY_QUANTA;

        let days_i64 = i64::try_from(days_since).map_err(|_| LeapError::Overflow)?;
        let mut mjd = entry.mjd.checked_add(days_i64).ok_or(LeapError::Overflow)?;
        let mut quanta_of_day = rem_quanta;

        // During a positive leap second at the end of (next.mjd - 1), `entry.mjd + days_since`
        // reaches `next.mjd` while `tai_quanta < next.tai_start_quanta`. Map it to `23:59:60.x`
        // on day `next.mjd - 1`.
        if let Some(next) = self.entries.get(idx + 1)
            && mjd >= next.mjd
        {
            mjd = next.mjd - 1;
            let day_start_tai = mjd_utc_midnight_to_tai_quanta(mjd, entry.dtai_seconds)?;
            quanta_of_day = tai_quanta
                .checked_sub(day_start_tai)
                .ok_or(LeapError::Overflow)?;
        }

        let validity = self.validity_for_mjd(mjd);
        Ok((mjd, quanta_of_day, validity))
    }

    fn entry_index_for_mjd(&self, mjd: i64) -> Result<usize, LeapError> {
        if mjd < self.entries[0].mjd {
            return Err(LeapError::Before1972);
        }
        Ok(match self.entries.binary_search_by_key(&mjd, |e| e.mjd) {
            Ok(i) => i,
            Err(i) => i - 1,
        })
    }

    fn validity_for_mjd(&self, mjd: i64) -> LeapValidity {
        if mjd >= self.expiry_mjd {
            LeapValidity::BeyondExpiry
        } else {
            LeapValidity::Known
        }
    }
}

fn ntp_to_mjd(ntp: u64) -> Result<i64, LeapError> {
    let days = i64::try_from(ntp / (SECONDS_PER_DAY as u64)).map_err(|_| LeapError::Overflow)?;
    days.checked_add(NTP_MJD_OFFSET).ok_or(LeapError::Overflow)
}

fn mjd_utc_midnight_to_tai_quanta(mjd: i64, dtai_seconds: i64) -> Result<i128, LeapError> {
    let days_from_j2000_midnight = (mjd as i128)
        .checked_sub(J2000_MIDNIGHT_MJD as i128)
        .ok_or(LeapError::Overflow)?;
    let utc_quanta = days_from_j2000_midnight
        .checked_mul(DAY_QUANTA)
        .ok_or(LeapError::Overflow)?
        .checked_sub(HALF_DAY_QUANTA)
        .ok_or(LeapError::Overflow)?;
    let dtai_quanta = (dtai_seconds as i128)
        .checked_mul(QUANTUM_PER_SECOND)
        .ok_or(LeapError::Overflow)?;
    utc_quanta
        .checked_add(dtai_quanta)
        .ok_or(LeapError::Overflow)
}
