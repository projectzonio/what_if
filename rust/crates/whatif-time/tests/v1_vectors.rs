//! V1 astronomical time-scale verification tests (`WI-026`, `D-036`, `D-021`, `ADR-001`, `ADR-002`).
//!
//! Zero floating-point arithmetic is used anywhere in this test suite.

use whatif_time::astro::{
    AstroError, AstroMapping, T77_QUANTA, TDB0_QUANTA, Tai, Tcb, Tcg, Tdb, Tt, Ut1, Utc,
};
use whatif_time::leap::{DAY_QUANTA, FIRST_LEAP_MJD, LeapError, LeapTable, LeapValidity};
use whatif_time::{QUANTUM_PER_SECOND, WorldDuration, WorldInstant};

const VECTORS_CSV: &str = include_str!("../data/erfa/vectors.csv");

/// Parses a decimal string `s` into `(numerator, denominator)` with `denominator = 10^frac_digits`.
fn parse_decimal_rational(s: &str) -> (i128, i128) {
    let s = s.trim();
    let (neg, unsigned) = if let Some(rest) = s.strip_prefix('-') {
        (true, rest)
    } else if let Some(rest) = s.strip_prefix('+') {
        (false, rest)
    } else {
        (false, s)
    };
    let (int_part, frac_part) = match unsigned.split_once('.') {
        Some((i, f)) => (i, f),
        None => (unsigned, ""),
    };
    let mut den: i128 = 1;
    for _ in 0..frac_part.len() {
        den = den.checked_mul(10).expect("decimal denominator fits i128");
    }
    let int_val: i128 = if int_part.is_empty() {
        0
    } else {
        int_part.parse().expect("valid integer part")
    };
    let frac_val: i128 = if frac_part.is_empty() {
        0
    } else {
        frac_part.parse().expect("valid fractional part")
    };
    let mag = int_val
        .checked_mul(den)
        .expect("decimal magnitude")
        .checked_add(frac_val)
        .expect("decimal magnitude");
    let num = if neg { -mag } else { mag };
    (num, den)
}

fn gcd(mut a: i128, mut b: i128) -> i128 {
    a = a.abs();
    b = b.abs();
    while b != 0 {
        let t = a % b;
        a = b;
        b = t;
    }
    a
}

fn round_half_away_from_zero(num: i128, den: i128) -> i128 {
    assert!(den > 0);
    let q = num / den;
    let r = num % den;
    if r == 0 {
        return q;
    }
    if r.abs() * 2 >= den {
        if r > 0 { q + 1 } else { q - 1 }
    } else {
        q
    }
}

/// Converts a 2-part Julian Date `(d1, d2)` decimal string pair to quanta from J2000.0 (`JD 2451545.0`),
/// rounded with `HalfAwayFromZero`.
fn jd_pair_to_quanta(d1: &str, d2: &str) -> i128 {
    let (n1, den1) = parse_decimal_rational(d1);
    let (n2, den2) = parse_decimal_rational(d2);
    let g = gcd(den1, den2);
    let lcm = (den1 / g).checked_mul(den2).expect("lcm fits i128");
    let sum_num = n1
        .checked_mul(lcm / den1)
        .unwrap()
        .checked_add(n2.checked_mul(lcm / den2).unwrap())
        .unwrap();
    let j2000_num = 2_451_545_i128.checked_mul(lcm).unwrap();
    let days_from_j2000_num = sum_num.checked_sub(j2000_num).unwrap();
    let g2 = gcd(days_from_j2000_num, lcm);
    let red_num = days_from_j2000_num / g2;
    let red_den = lcm / g2;
    let q_num = red_num.checked_mul(DAY_QUANTA).unwrap();
    round_half_away_from_zero(q_num, red_den)
}

/// Converts a 2-part UTC Julian Date `(d1, d2)` to `Utc { mjd, quanta_of_day }` using exact
/// rational arithmetic, accounting for leap-second day length (`86400` or `86401` s).
fn utc_jd_pair_to_utc(d1: &str, d2: &str, table: &LeapTable) -> Utc {
    let (n1, den1) = parse_decimal_rational(d1);
    let (n2, den2) = parse_decimal_rational(d2);
    let g = gcd(den1, den2);
    let lcm = (den1 / g).checked_mul(den2).expect("lcm fits i128");
    let sum_num = n1
        .checked_mul(lcm / den1)
        .unwrap()
        .checked_add(n2.checked_mul(lcm / den2).unwrap())
        .unwrap();
    // MJD = JD - 2400000.5 = JD - 4800001 / 2
    let g_mjd = gcd(lcm, 2);
    let mjd_den = (lcm / g_mjd).checked_mul(2).unwrap();
    let mjd_num = sum_num
        .checked_mul(mjd_den / lcm)
        .unwrap()
        .checked_sub(4_800_001_i128 * (mjd_den / 2))
        .unwrap();
    let mjd_i128 = mjd_num.div_euclid(mjd_den);
    let frac_num = mjd_num.rem_euclid(mjd_den);
    let mjd = i64::try_from(mjd_i128).unwrap();
    let day_len_sec = table.day_length_seconds(mjd).unwrap() as i128;
    let day_len_quanta = day_len_sec * QUANTUM_PER_SECOND;
    let g_f = gcd(frac_num, mjd_den);
    let red_frac_num = frac_num / g_f;
    let red_frac_den = mjd_den / g_f;
    let quanta_of_day = round_half_away_from_zero(
        red_frac_num.checked_mul(day_len_quanta).unwrap(),
        red_frac_den,
    );
    Utc { mjd, quanta_of_day }
}

fn seconds_str_to_quanta(s: &str) -> i128 {
    let (num, den) = parse_decimal_rational(s);
    let g = gcd(num, den);
    let red_num = num / g;
    let red_den = den / g;
    round_half_away_from_zero(red_num.checked_mul(QUANTUM_PER_SECOND).unwrap(), red_den)
}

#[test]
fn erfa_v1_vectors_match_to_exact_quantum() {
    let table = LeapTable::bundled();
    let mut lines = VECTORS_CSV.lines();
    let header = lines.next().expect("CSV header");
    assert_eq!(
        header,
        "func,case_id,in_d1,in_d2,in_extra,exp_d1,exp_d2,exp_extra"
    );

    let mut count = 0usize;
    for line in lines {
        if line.trim().is_empty() {
            continue;
        }
        let cols: Vec<&str> = line.split(',').collect();
        assert_eq!(cols.len(), 8, "unexpected CSV column count: {line}");
        let (func, case_id, in_d1, in_d2, in_extra, exp_d1, exp_d2, exp_extra) = (
            cols[0], cols[1], cols[2], cols[3], cols[4], cols[5], cols[6], cols[7],
        );

        match func {
            "eraTaitt" => {
                let actual = Tai::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tt()
                    .unwrap();
                let expected = Tt::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTttai" => {
                let actual = Tt::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tai()
                    .unwrap();
                let expected = Tai::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTaiutc" => {
                let (actual, val) = Tai::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_utc(table)
                    .unwrap();
                assert_eq!(val, LeapValidity::Known);
                let expected = utc_jd_pair_to_utc(exp_d1, exp_d2, table);
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraUtctai" => {
                let utc = utc_jd_pair_to_utc(in_d1, in_d2, table);
                let (actual, val) = utc.to_tai(table).unwrap();
                assert_eq!(val, LeapValidity::Known);
                let expected = Tai::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraDat" => {
                let mjd: i64 = in_d1.parse().unwrap();
                let (dtai, val) = table.dtai_at_mjd(mjd).unwrap();
                assert_eq!(val, LeapValidity::Known);
                let expected_q = seconds_str_to_quanta(exp_extra);
                assert_eq!(
                    (dtai as i128) * QUANTUM_PER_SECOND,
                    expected_q,
                    "{func} {case_id}"
                );
            }
            "eraTttcg" => {
                let actual = Tt::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tcg()
                    .unwrap();
                let expected = Tcg::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTcgtt" => {
                let actual = Tcg::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tt()
                    .unwrap();
                let expected = Tt::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTdbtcb" => {
                let actual = Tdb::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tcb()
                    .unwrap();
                let expected = Tcb::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTcbtdb" => {
                let actual = Tcb::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tdb()
                    .unwrap();
                let expected = Tdb::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTttdb" => {
                let dtr = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Tt::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tdb(dtr)
                    .unwrap();
                let expected = Tdb::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTdbtt" => {
                let dtr = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Tdb::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tt(dtr)
                    .unwrap();
                let expected = Tt::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTaiut1" => {
                let dta = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Tai::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_ut1(dta)
                    .unwrap();
                let expected = Ut1::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraUt1tai" => {
                let dta = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Ut1::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tai(dta)
                    .unwrap();
                let expected = Tai::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraUtcut1" => {
                let utc = utc_jd_pair_to_utc(in_d1, in_d2, table);
                let dut1 = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let (actual, val) = utc.to_ut1(dut1, table).unwrap();
                assert_eq!(val, LeapValidity::Known);
                let expected = Ut1::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraUt1utc" => {
                let dut1 = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let (actual, val) = Ut1::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_utc(dut1, table)
                    .unwrap();
                assert_eq!(val, LeapValidity::Known);
                let expected = utc_jd_pair_to_utc(exp_d1, exp_d2, table);
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraTtut1" => {
                let dt = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Tt::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_ut1(dt)
                    .unwrap();
                let expected = Ut1::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraUt1tt" => {
                let dt = WorldDuration::from_quanta(seconds_str_to_quanta(in_extra));
                let actual = Ut1::from_quanta(jd_pair_to_quanta(in_d1, in_d2))
                    .to_tt(dt)
                    .unwrap();
                let expected = Tt::from_quanta(jd_pair_to_quanta(exp_d1, exp_d2));
                assert_eq!(actual, expected, "{func} {case_id}");
            }
            "eraD2dtf" => {
                let actual = utc_jd_pair_to_utc(in_d1, in_d2, table);
                let exp_mjd: i64 = exp_d1.parse().unwrap();
                let exp_q = seconds_str_to_quanta(exp_d2);
                assert_eq!(
                    actual,
                    Utc {
                        mjd: exp_mjd,
                        quanta_of_day: exp_q
                    },
                    "{func} {case_id}"
                );
            }
            "eraDtf2d" => {
                let in_mjd: i64 = in_d1.parse().unwrap();
                let in_q = seconds_str_to_quanta(in_d2);
                let (tai, val) = Utc::new(in_mjd, in_q, table)
                    .unwrap()
                    .0
                    .to_tai(table)
                    .unwrap();
                assert_eq!(val, LeapValidity::Known);
                // Re-verify UTC -> TAI -> UTC preserves the 23:59:60.13599 leap second,
                // and that the UTC day fraction (in_q / 86401s) matches ERFA's JD.
                let (rt_utc, _) = tai.to_utc(table).unwrap();
                assert_eq!(
                    rt_utc,
                    Utc {
                        mjd: in_mjd,
                        quanta_of_day: in_q
                    }
                );
                let reconstructed = utc_jd_pair_to_utc(exp_d1, exp_d2, table);
                assert_eq!(reconstructed, rt_utc, "{func} {case_id}");
            }
            other => panic!("Unexpected ERFA function in CSV: {other}"),
        }
        count += 1;
    }
    assert_eq!(count, 21, "expected 21 ERFA V1 vector rows");
}

#[test]
fn all_27_leap_second_transitions_are_continuous_and_invertible() {
    let table = LeapTable::bundled();
    let entries = table.entries();
    assert_eq!(entries.len(), 28, "1972-01-01 base + 27 transitions");

    for pair in entries.windows(2) {
        let prev = pair[0];
        let next = pair[1];
        assert_eq!(next.dtai_seconds - prev.dtai_seconds, 1);

        let leap_day_mjd = next.mjd - 1;
        assert_eq!(table.day_length_seconds(leap_day_mjd).unwrap(), 86_401);

        let leap_sec_start = 86_400_i128 * QUANTUM_PER_SECOND;
        let leap_sec_mid = leap_sec_start + QUANTUM_PER_SECOND / 2;
        let last_q_before = 86_401_i128 * QUANTUM_PER_SECOND - 1;

        let mut tai_samples = Vec::new();
        for q_of_day in [
            leap_sec_start - 1,
            leap_sec_start,
            leap_sec_mid,
            last_q_before,
        ] {
            let (utc, val) = Utc::new(leap_day_mjd, q_of_day, table).unwrap();
            assert_eq!(val, LeapValidity::Known);
            let (tai, val2) = utc.to_tai(table).unwrap();
            assert_eq!(val2, LeapValidity::Known);
            let (rt_utc, val3) = tai.to_utc(table).unwrap();
            assert_eq!(val3, LeapValidity::Known);
            assert_eq!(rt_utc, utc);
            tai_samples.push(tai);
        }

        // Whole 23:59:60 spans exactly 1 second in TAI.
        assert_eq!(
            tai_samples[3].quanta() - tai_samples[1].quanta() + 1,
            QUANTUM_PER_SECOND
        );
        // No gap and no overlap across the midnight boundary into next.mjd 00:00:00.
        let (first_after_utc, _) = Utc::new(next.mjd, 0, table).unwrap();
        let (first_after_tai, _) = first_after_utc.to_tai(table).unwrap();
        assert_eq!(first_after_tai.quanta(), tai_samples[3].quanta() + 1);
        let (rt_after, _) = first_after_tai.to_utc(table).unwrap();
        assert_eq!(rt_after, first_after_utc);
    }
}

#[test]
fn pseudorandom_round_trips_over_100k_instants() {
    let table = LeapTable::bundled();
    let ten_k_years_q: i128 = 10_000_i128 * 365 * DAY_QUANTA;
    let tai_1972_q = table.entries()[0].tai_start_quanta;

    let mut state: u64 = 0x5EED_2026_0026_0001;
    let mut next_u64 = || -> u64 {
        state = state
            .wrapping_mul(6_364_136_223_846_793_005)
            .wrapping_add(1_442_695_040_888_963_407);
        state
    };

    for i in 0..100_000usize {
        let hi = next_u64() as u128;
        let lo = next_u64() as u128;
        let raw = ((hi << 64) | lo) as i128;
        let q = raw.rem_euclid(2 * ten_k_years_q) - ten_k_years_q;

        // TT <-> TAI
        let tt = Tt::from_quanta(q);
        let tai = tt.to_tai().unwrap();
        assert_eq!(tai.to_tt().unwrap(), tt, "TT<->TAI iter {i}");

        // TT <-> TCG (<= 1 q)
        let tcg = tt.to_tcg().unwrap();
        let tt_from_tcg = tcg.to_tt().unwrap();
        assert!(
            (tt_from_tcg.quanta() - tt.quanta()).abs() <= 1,
            "TT<->TCG iter {i}"
        );

        // TDB <-> TCB (<= 1 q)
        let tdb = Tdb::from_quanta(q);
        let tcb = tdb.to_tcb().unwrap();
        let tdb_from_tcb = tcb.to_tdb().unwrap();
        assert!(
            (tdb_from_tcb.quanta() - tdb.quanta()).abs() <= 1,
            "TDB<->TCB iter {i}"
        );

        // TT <-> TDB (exact)
        let dtr = WorldDuration::from_quanta((raw % 3_000_000) - 1_500_000);
        assert_eq!(
            tt.to_tdb(dtr).unwrap().to_tt(dtr).unwrap(),
            tt,
            "TT<->TDB iter {i}"
        );

        // UT1 identity (TAI <-> UT1, TT <-> UT1)
        let dta = WorldDuration::from_quanta(-50_000_000_000 + (raw % 100_000_000));
        assert_eq!(
            tai.to_ut1(dta).unwrap().to_tai(dta).unwrap(),
            tai,
            "TAI<->UT1 iter {i}"
        );
        assert_eq!(
            tt.to_ut1(dta).unwrap().to_tt(dta).unwrap(),
            tt,
            "TT<->UT1 iter {i}"
        );

        // AstroMapping round-trip
        let inst = WorldInstant::from_quanta(q);
        let custom_map = AstroMapping {
            tt_at_epoch: Tt::from_quanta(123_456_789),
        };
        assert_eq!(
            AstroMapping::J2000_TT
                .from_tt(AstroMapping::J2000_TT.to_tt(inst).unwrap())
                .unwrap(),
            inst
        );
        assert_eq!(
            custom_map.from_tt(custom_map.to_tt(inst).unwrap()).unwrap(),
            inst
        );

        // UTC <-> TAI and UTC <-> UT1 (only from 1972-01-01 onwards)
        let tai_post_1972 = Tai::from_quanta(tai_1972_q + raw.rem_euclid(ten_k_years_q));
        let (utc, _) = tai_post_1972.to_utc(table).unwrap();
        let (tai_rt, _) = utc.to_tai(table).unwrap();
        assert_eq!(tai_rt, tai_post_1972, "UTC<->TAI iter {i}");

        let dut1 = WorldDuration::from_quanta((raw % 1_000_000_000) - 500_000_000);
        let (ut1, _) = utc.to_ut1(dut1, table).unwrap();
        let (utc_rt, _) = ut1.to_utc(dut1, table).unwrap();
        assert_eq!(utc_rt, utc, "UTC<->UT1 iter {i}");
    }
}

#[test]
fn overflow_before_1972_invalid_utc_and_expiry_flags() {
    let table = LeapTable::bundled();
    let d_pos = WorldDuration::from_quanta(1);
    let d_neg = WorldDuration::from_quanta(-1);

    // Overflow on i128::MAX / MIN for every conversion
    assert_eq!(
        Tai::from_quanta(i128::MAX).to_tt(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MIN).to_tai(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MAX).to_tcg(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MIN).to_tcg(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tcg::from_quanta(i128::MAX).to_tt(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tcg::from_quanta(i128::MIN).to_tt(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tdb::from_quanta(i128::MAX).to_tcb(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tdb::from_quanta(i128::MIN).to_tcb(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tcb::from_quanta(i128::MAX).to_tdb(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tcb::from_quanta(i128::MIN).to_tdb(),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MAX).to_tdb(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tdb::from_quanta(i128::MIN).to_tt(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tai::from_quanta(i128::MAX).to_ut1(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MIN).to_tai(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MIN).to_ut1(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MAX).to_tt(d_pos),
        Err(AstroError::Overflow)
    );
    let offset_map = AstroMapping {
        tt_at_epoch: Tt::from_quanta(10),
    };
    assert_eq!(
        offset_map.to_tt(WorldInstant::from_quanta(i128::MAX)),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        offset_map.from_tt(Tt::from_quanta(i128::MIN)),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MAX).checked_add(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MIN).checked_sub(d_pos),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MAX).checked_duration_since(Tt::from_quanta(-1)),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tt::from_quanta(i128::MIN).checked_duration_since(Tt::from_quanta(1)),
        Err(AstroError::Overflow)
    );
    let _ = d_neg;

    // Before 1972-01-01
    assert_eq!(
        table.dtai_at_mjd(FIRST_LEAP_MJD - 1),
        Err(LeapError::Before1972)
    );
    assert_eq!(
        Utc::new(FIRST_LEAP_MJD - 1, 0, table),
        Err(AstroError::Leap(LeapError::Before1972))
    );
    let tai_before_1972 = Tai::from_quanta(table.entries()[0].tai_start_quanta - 1);
    assert_eq!(
        tai_before_1972.to_utc(table),
        Err(AstroError::Leap(LeapError::Before1972))
    );

    // Invalid UTC seconds
    assert_eq!(
        Utc::new(FIRST_LEAP_MJD, -1, table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );
    assert_eq!(
        Utc::new(FIRST_LEAP_MJD, DAY_QUANTA, table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );
    // 1972-06-30 (MJD 41498) has a leap second (86,401 s), so 86,401*Q is out of range.
    assert_eq!(
        Utc::new(41_498, 86_401 * QUANTUM_PER_SECOND, table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );

    // Beyond expiry
    let expiry_mjd = table.expiry_mjd();
    let (_, val_before) = table.dtai_at_mjd(expiry_mjd - 1).unwrap();
    let (_, val_at) = table.dtai_at_mjd(expiry_mjd).unwrap();
    assert_eq!(val_before, LeapValidity::Known);
    assert_eq!(val_at, LeapValidity::BeyondExpiry);

    // Additional overflow / extreme-value checks for Tai::to_utc, Utc::to_tai, Utc::to_ut1, Ut1::to_utc
    assert_eq!(
        Tai::from_quanta(i128::MAX).to_utc(table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Tai::from_quanta(i128::MIN).to_utc(table),
        Err(AstroError::Leap(LeapError::Before1972))
    );

    let (tai_max_mjd, val_max_mjd) = Utc {
        mjd: i64::MAX,
        quanta_of_day: 0,
    }
    .to_tai(table)
    .unwrap();
    assert_eq!(val_max_mjd, LeapValidity::BeyondExpiry);
    assert!(tai_max_mjd.quanta() > 0);
    assert_eq!(
        Utc {
            mjd: i64::MIN,
            quanta_of_day: 0,
        }
        .to_tai(table),
        Err(AstroError::Leap(LeapError::Before1972))
    );
    assert_eq!(
        Utc {
            mjd: FIRST_LEAP_MJD,
            quanta_of_day: i128::MAX,
        }
        .to_tai(table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );
    assert_eq!(
        Utc {
            mjd: FIRST_LEAP_MJD,
            quanta_of_day: i128::MIN,
        }
        .to_tai(table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );

    let (_, val_ut1_max_mjd) = Utc {
        mjd: i64::MAX,
        quanta_of_day: 0,
    }
    .to_ut1(WorldDuration::from_quanta(0), table)
    .unwrap();
    assert_eq!(val_ut1_max_mjd, LeapValidity::BeyondExpiry);
    assert_eq!(
        Utc {
            mjd: i64::MAX,
            quanta_of_day: 0,
        }
        .to_ut1(WorldDuration::from_quanta(i128::MAX), table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Utc {
            mjd: FIRST_LEAP_MJD,
            quanta_of_day: 0,
        }
        .to_ut1(WorldDuration::from_quanta(i128::MIN), table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Utc {
            mjd: i64::MIN,
            quanta_of_day: 0,
        }
        .to_ut1(d_pos, table),
        Err(AstroError::Leap(LeapError::Before1972))
    );
    assert_eq!(
        Utc {
            mjd: FIRST_LEAP_MJD,
            quanta_of_day: i128::MAX,
        }
        .to_ut1(d_pos, table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );

    assert_eq!(
        Ut1::from_quanta(i128::MAX).to_utc(d_pos, table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MAX).to_utc(d_neg, table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MIN).to_utc(d_pos, table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MIN).to_utc(WorldDuration::from_quanta(0), table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(table.entries()[0].tai_start_quanta - DAY_QUANTA)
            .to_utc(WorldDuration::from_quanta(0), table),
        Err(AstroError::Leap(LeapError::Before1972))
    );
    assert_eq!(
        Ut1::from_quanta(0).to_utc(WorldDuration::from_quanta(i128::MIN), table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(table.entries()[0].tai_start_quanta)
            .to_utc(WorldDuration::from_quanta(i128::MAX), table),
        Err(AstroError::Overflow)
    );
    assert_eq!(
        Ut1::from_quanta(i128::MAX / 2).to_utc(WorldDuration::from_quanta(0), table),
        Err(AstroError::Overflow)
    );
}

#[test]
fn exact_fraction_sensitivity_for_lg_and_lb() {
    // Independently derived T77 (1977-01-01 00:00:32.184) and TDB0 (-6.55e-5 s) from DJM77=43144, J2000=51544.5.
    const EXPECTED_T77_QUANTA: i128 =
        -(((51_544_i128 - 43_144) * 86_400 + 43_200) * QUANTUM_PER_SECOND) + 32_184 * 1_440_000;
    const EXPECTED_TDB0_QUANTA: i128 = -655 * 144;
    assert_eq!(T77_QUANTA, EXPECTED_T77_QUANTA);
    assert_eq!(TDB0_QUANTA, EXPECTED_TDB0_QUANTA);

    // At TT = T77 + (10^19 - 6_969_290_134), TCG = TT + 6_969_290_134 exactly (1 ULP of L_G = 1 q).
    const EXPECTED_LG_NUM: i128 = 6_969_290_134;
    const EXPECTED_LG_DEN: i128 = 10_000_000_000_000_000_000;
    let tt = Tt::from_quanta(EXPECTED_T77_QUANTA + (EXPECTED_LG_DEN - EXPECTED_LG_NUM));
    let tcg = tt.to_tcg().unwrap();
    assert_eq!(tcg.quanta(), tt.quanta() + EXPECTED_LG_NUM);

    // At TDB = TDB0 + T77 + (10^17 - 1_550_519_768), TCB = (TDB - TDB0) + 1_550_519_768 exactly (1 ULP of L_B = 1 q).
    const EXPECTED_LB_NUM: i128 = 1_550_519_768;
    const EXPECTED_LB_DEN: i128 = 100_000_000_000_000_000;
    let tdb = Tdb::from_quanta(
        EXPECTED_TDB0_QUANTA + EXPECTED_T77_QUANTA + (EXPECTED_LB_DEN - EXPECTED_LB_NUM),
    );
    let tcb = tdb.to_tcb().unwrap();
    assert_eq!(
        tcb.quanta(),
        (tdb.quanta() - EXPECTED_TDB0_QUANTA) + EXPECTED_LB_NUM
    );
}

#[test]
fn tcg_to_tt_exact_half_away_from_zero() {
    // TCG = T77 +/- 2.5e18 q gives exact half-quantum remainder: 6_969_290_134 * 2.5e18 / 1e19 = 1_742_322_533.5 q.
    const EXPECTED_T77_QUANTA: i128 =
        -(((51_544_i128 - 43_144) * 86_400 + 43_200) * QUANTUM_PER_SECOND) + 32_184 * 1_440_000;
    const DELTA: i128 = 2_500_000_000_000_000_000;
    const INT_SHIFT: i128 = 1_742_322_533;

    // Positive result: (T77 + DELTA) - (INT_SHIFT + 0.5) > 0 -> HalfAwayFromZero rounds to -(INT_SHIFT) -> tcg - INT_SHIFT.
    let tcg_pos = Tcg::from_quanta(EXPECTED_T77_QUANTA + DELTA);
    assert!(tcg_pos.quanta() > 0);
    let tt_pos = tcg_pos.to_tt().unwrap();
    assert_eq!(tt_pos.quanta(), tcg_pos.quanta() - INT_SHIFT);

    // Negative result: (T77 - DELTA) + (INT_SHIFT + 0.5) < 0 -> HalfAwayFromZero rounds to +(INT_SHIFT) -> tcg + INT_SHIFT.
    let tcg_neg = Tcg::from_quanta(EXPECTED_T77_QUANTA - DELTA);
    assert!(tcg_neg.quanta() < 0);
    let tt_neg = tcg_neg.to_tt().unwrap();
    assert_eq!(tt_neg.quanta(), tcg_neg.quanta() + INT_SHIFT);
}

#[test]
fn ut1_to_utc_ambiguity_and_boundary_identities() {
    let table = LeapTable::bundled();
    let entries = table.entries();
    let dut1_values = [
        -900_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
        -300_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
        0,
        300_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
        900_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
    ];

    for pair in entries.windows(2) {
        let prev = pair[0];
        let next = pair[1];
        let leap_mjd = next.mjd - 1;

        let ambiguous_instants = [
            // 23:59:60 (first, middle, last quantum)
            Utc {
                mjd: leap_mjd,
                quanta_of_day: 86_400 * QUANTUM_PER_SECOND,
            },
            Utc {
                mjd: leap_mjd,
                quanta_of_day: 86_400 * QUANTUM_PER_SECOND + QUANTUM_PER_SECOND / 2,
            },
            Utc {
                mjd: leap_mjd,
                quanta_of_day: 86_401 * QUANTUM_PER_SECOND - 1,
            },
            // 00:00:00 of next day (first and last quantum of first second)
            Utc {
                mjd: next.mjd,
                quanta_of_day: 0,
            },
            Utc {
                mjd: next.mjd,
                quanta_of_day: QUANTUM_PER_SECOND - 1,
            },
        ];

        let unambiguous_instants = [
            // Last quantum of 23:59:59
            Utc {
                mjd: leap_mjd,
                quanta_of_day: 86_400 * QUANTUM_PER_SECOND - 1,
            },
            // First quantum of 00:00:01
            Utc {
                mjd: next.mjd,
                quanta_of_day: QUANTUM_PER_SECOND,
            },
        ];

        for dut1_q in dut1_values {
            let dut1 = WorldDuration::from_quanta(dut1_q);

            for &utc in &ambiguous_instants {
                let (ut1, val) = utc.to_ut1(dut1, table).unwrap();
                assert_eq!(val, LeapValidity::Known);
                assert_eq!(
                    ut1.to_utc(dut1, table),
                    Err(AstroError::AmbiguousUt1),
                    "expected AmbiguousUt1 at {utc:?} with dut1={dut1_q}"
                );

                // Unambiguous path via dta = dut1 - DTAI(day)
                let day_dtai = if utc.mjd == leap_mjd {
                    prev.dtai_seconds
                } else {
                    next.dtai_seconds
                };
                let dta =
                    WorldDuration::from_quanta(dut1_q - (day_dtai as i128) * QUANTUM_PER_SECOND);
                let (tai, _) = utc.to_tai(table).unwrap();
                let ut1_via_tai = tai.to_ut1(dta).unwrap();
                assert_eq!(ut1_via_tai, ut1);
                let tai_rt = ut1_via_tai.to_tai(dta).unwrap();
                assert_eq!(tai_rt, tai);
                let (utc_rt, _) = tai_rt.to_utc(table).unwrap();
                assert_eq!(utc_rt, utc);
            }

            for &utc in &unambiguous_instants {
                let (ut1, val) = utc.to_ut1(dut1, table).unwrap();
                assert_eq!(val, LeapValidity::Known);
                let (utc_rt, val_rt) = ut1.to_utc(dut1, table).unwrap();
                assert_eq!(val_rt, LeapValidity::Known);
                assert_eq!(utc_rt, utc);

                let day_dtai = if utc.mjd == leap_mjd {
                    prev.dtai_seconds
                } else {
                    next.dtai_seconds
                };
                let dta =
                    WorldDuration::from_quanta(dut1_q - (day_dtai as i128) * QUANTUM_PER_SECOND);
                let (tai, _) = utc.to_tai(table).unwrap();
                let ut1_via_tai = tai.to_ut1(dta).unwrap();
                assert_eq!(ut1_via_tai, ut1);
                let tai_rt = ut1_via_tai.to_tai(dta).unwrap();
                assert_eq!(tai_rt, tai);
                let (utc_from_tai, _) = tai_rt.to_utc(table).unwrap();
                assert_eq!(utc_from_tai, utc);
            }
        }
    }
}

#[test]
fn leap_table_parse_rejects_malformed_inputs() {
    // MissingHeader: missing #$ or #@
    assert_eq!(
        LeapTable::parse("#@ 4023129600\n2272060800 10\n"),
        Err(LeapError::MissingHeader)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n2272060800 10\n"),
        Err(LeapError::MissingHeader)
    );

    // NonMonotonic: reverse order, duplicate, or non-whole-day NTP timestamp
    assert_eq!(
        LeapTable::parse(
            "#$ 3992312697\n#@ 4023129600\n2272060800 10\n2303683200 11\n2287785600 12\n"
        ),
        Err(LeapError::NonMonotonic)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10\n2272060800 11\n"),
        Err(LeapError::NonMonotonic)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060801 10\n"),
        Err(LeapError::NonMonotonic)
    );

    // InvalidFormat: third column, non-numeric field, or first entry != 1972-01-01
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10 99\n"),
        Err(LeapError::InvalidFormat)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 abc\n"),
        Err(LeapError::InvalidFormat)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2287785600 11\n"),
        Err(LeapError::InvalidFormat)
    );

    // InvalidFormat: DTAI jump other than +1 or -1 (+2, 0, -2, extreme)
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10\n2287785600 12\n"),
        Err(LeapError::InvalidFormat)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10\n2287785600 10\n"),
        Err(LeapError::InvalidFormat)
    );
    assert_eq!(
        LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10\n2287785600 8\n"),
        Err(LeapError::InvalidFormat)
    );
    assert_eq!(
        LeapTable::parse(&format!(
            "#$ 3992312697\n#@ 4023129600\n2272060800 10\n2287785600 {}\n",
            i64::MIN
        )),
        Err(LeapError::InvalidFormat)
    );
}

#[test]
fn negative_leap_second_is_continuous_and_ut1_gap_returns_invalid_utc_second() {
    // Synthetic table: 1972-01-01 (MJD 41317, DTAI=10) -> 1972-07-01 (MJD 41499, DTAI=9, delta=-1).
    let table = LeapTable::parse("#$ 3992312697\n#@ 4023129600\n2272060800 10\n2287785600 9\n")
        .expect("valid -1 DTAI transition");

    let next_mjd = 41_499_i64;
    let leap_mjd = next_mjd - 1;
    assert_eq!(table.day_length_seconds(leap_mjd).unwrap(), 86_399);
    assert_eq!(table.day_length_seconds(next_mjd).unwrap(), 86_400);

    // 23:59:59.0 on the 86,399 s day is invalid.
    let skipped_sec_start = 86_399_i128 * QUANTUM_PER_SECOND;
    assert_eq!(
        Utc::new(leap_mjd, skipped_sec_start, &table),
        Err(AstroError::Leap(LeapError::InvalidUtcSecond))
    );
    assert_eq!(
        table.utc_parts_to_tai(leap_mjd, skipped_sec_start),
        Err(LeapError::InvalidUtcSecond)
    );

    // 23:59:58.999... (last valid quantum of leap_mjd) -> TAI + 1 q -> next_mjd 00:00:00.000...
    let (last_utc, val_last) = Utc::new(leap_mjd, skipped_sec_start - 1, &table).unwrap();
    assert_eq!(val_last, LeapValidity::Known);
    let (last_tai, _) = last_utc.to_tai(&table).unwrap();
    let (rt_last, _) = last_tai.to_utc(&table).unwrap();
    assert_eq!(rt_last, last_utc);

    let next_tai = Tai::from_quanta(last_tai.quanta() + 1);
    let (first_next_utc, val_next) = next_tai.to_utc(&table).unwrap();
    assert_eq!(val_next, LeapValidity::Known);
    assert_eq!(
        first_next_utc,
        Utc {
            mjd: next_mjd,
            quanta_of_day: 0,
        }
    );

    // Ut1::to_utc across the skipped second [86_399*Q, 86_400*Q) must return InvalidUtcSecond, never Before1972.
    let dut1_values = [
        -900_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
        0,
        900_000_000_i128 * (QUANTUM_PER_SECOND / 1_000_000_000),
    ];
    for dut1_q in dut1_values {
        let dut1 = WorldDuration::from_quanta(dut1_q);

        // Unambiguous just before the gap (23:59:58.999...) and right after (00:00:00.0).
        let (ut1_before, _) = last_utc.to_ut1(dut1, &table).unwrap();
        assert_eq!(ut1_before.to_utc(dut1, &table).unwrap().0, last_utc);

        let (ut1_after, _) = first_next_utc.to_ut1(dut1, &table).unwrap();
        assert_eq!(ut1_after.to_utc(dut1, &table).unwrap().0, first_next_utc);

        // Inside the 1-second UT1 gap: start, middle, and end.
        for offset in [1_i128, QUANTUM_PER_SECOND / 2, QUANTUM_PER_SECOND] {
            let ut1_gap = Ut1::from_quanta(ut1_before.quanta() + offset);
            assert_eq!(
                ut1_gap.to_utc(dut1, &table),
                Err(AstroError::Leap(LeapError::InvalidUtcSecond)),
                "expected InvalidUtcSecond in negative leap gap for dut1={dut1_q}, offset={offset}"
            );
        }
    }
}
