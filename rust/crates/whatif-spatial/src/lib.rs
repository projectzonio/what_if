//! Canonical spatial state contracts (`PE-004`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §3.2 (MB:94-99).

/// Proposed cell edge length in metres: `2^15 m = 32_768.0 m` (`PE-004`, MB §3.2).
///
/// Proposal, unmeasured (validation parameter `OQ-05`).
pub const DEFAULT_CELL_SIZE_METERS: f64 = 32_768.0;

/// Reference frame identifier (`PE-004`, MB §3.2).
///
/// Width (`u64`) is a proposal; format/generator remains open (`B4:60`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct FrameId(pub u64);

/// Spatial anchor identifier within a reference frame (`PE-004`, MB §3.2).
///
/// Width (`u64`) is a proposal; format/generator remains open (`B4:60`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct AnchorId(pub u64);

/// Errors returned when validating or normalizing `SpatialState` (`PE-004`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SpatialError {
    InvalidCellSize,
    NonFiniteCoordinate,
    CellOverflow,
}

/// Canonical spatial coordinates `(FrameId, AnchorId, Cell[i64; 3], Local[f64; 3])` (`PE-004`, MB §3.2).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct SpatialState {
    pub frame_id: FrameId,
    pub anchor_id: AnchorId,
    pub cell: [i64; 3],
    pub local: [f64; 3],
}

impl SpatialState {
    /// Normalizes `local` into `[0.0, cell_size)` and carries whole cells into `cell` (`PE-004`).
    ///
    /// Atomic on error: `self` is left unchanged if any axis fails validation or overflows `i64`.
    #[inline]
    pub fn normalize(&mut self, cell_size: f64) -> Result<(), SpatialError> {
        if !(cell_size > 0.0 && cell_size < f64::INFINITY) {
            return Err(SpatialError::InvalidCellSize);
        }
        let x0 = self.local[0];
        let x1 = self.local[1];
        let x2 = self.local[2];
        if x0 >= 0.0 && x0 < cell_size && x1 >= 0.0 && x1 < cell_size && x2 >= 0.0 && x2 < cell_size
        {
            if (x0 == 0.0) || (x1 == 0.0) || (x2 == 0.0) {
                self.local[0] = x0 + 0.0;
                self.local[1] = x1 + 0.0;
                self.local[2] = x2 + 0.0;
            }
            return Ok(());
        }
        self.normalize_slow(cell_size)
    }

    #[cold]
    #[inline(never)]
    fn normalize_slow(&mut self, cell_size: f64) -> Result<(), SpatialError> {
        const MAX_SHIFT_BOUND: f64 = 18_446_744_073_709_551_616.0; // 2^64, exact in f64
        const I64_EXACT_BOUND: f64 = 9_007_199_254_740_991.0; // 2^53 - 1

        let mut next_cell = self.cell;
        let mut next_local = self.local;
        for i in 0..3 {
            let x = next_local[i];
            if x >= 0.0 && x < cell_size {
                if x == 0.0 {
                    next_local[i] = 0.0;
                }
                continue;
            }
            if !x.is_finite() {
                return Err(SpatialError::NonFiniteCoordinate);
            }
            if x >= -cell_size && x < 0.0 {
                let mut shift = -1_i64;
                let mut rem = x + cell_size;
                if rem >= cell_size {
                    shift = 0;
                    rem = 0.0;
                }
                next_cell[i] = next_cell[i]
                    .checked_add(shift)
                    .ok_or(SpatialError::CellOverflow)?;
                next_local[i] = if rem == 0.0 { 0.0 } else { rem };
                continue;
            }
            if x >= cell_size && x < 2.0 * cell_size {
                let mut shift = 1_i64;
                let mut rem = x - cell_size;
                if rem >= cell_size {
                    shift = 2;
                    rem = 0.0;
                }
                next_cell[i] = next_cell[i]
                    .checked_add(shift)
                    .ok_or(SpatialError::CellOverflow)?;
                next_local[i] = if rem == 0.0 { 0.0 } else { rem };
                continue;
            }

            let mut shift = (x / cell_size).floor();
            let mut rem = x - shift * cell_size;
            if rem >= cell_size {
                shift += 1.0;
                rem = 0.0;
            } else if rem < 0.0 {
                shift -= 1.0;
                rem += cell_size;
                if rem >= cell_size {
                    shift += 1.0;
                    rem = 0.0;
                }
            }
            if !shift.is_finite() || !(-MAX_SHIFT_BOUND..=MAX_SHIFT_BOUND).contains(&shift) {
                return Err(SpatialError::CellOverflow);
            }
            if (-I64_EXACT_BOUND..=I64_EXACT_BOUND).contains(&shift) {
                next_cell[i] = next_cell[i]
                    .checked_add(shift as i64)
                    .ok_or(SpatialError::CellOverflow)?;
            } else {
                let sum = i128::from(next_cell[i])
                    .checked_add(shift as i128)
                    .ok_or(SpatialError::CellOverflow)?;
                next_cell[i] = i64::try_from(sum).map_err(|_| SpatialError::CellOverflow)?;
            }
            next_local[i] = if rem == 0.0 { 0.0 } else { rem };
        }
        self.cell = next_cell;
        self.local = next_local;
        Ok(())
    }

    /// Normalizes `local` using [`DEFAULT_CELL_SIZE_METERS`] (`PE-004`).
    #[inline]
    pub fn normalize_default(&mut self) -> Result<(), SpatialError> {
        self.normalize(DEFAULT_CELL_SIZE_METERS)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn state(cell: [i64; 3], local: [f64; 3]) -> SpatialState {
        SpatialState {
            frame_id: FrameId(1),
            anchor_id: AnchorId(1),
            cell,
            local,
        }
    }

    #[test]
    fn normalizes_boundary_and_negative_coordinates() {
        let mut s = state(
            [0, 0, 0],
            [DEFAULT_CELL_SIZE_METERS, -0.5, -DEFAULT_CELL_SIZE_METERS],
        );
        s.normalize_default().unwrap();
        assert_eq!(s.cell, [1, -1, -1]);
        assert_eq!(s.local, [0.0, DEFAULT_CELL_SIZE_METERS - 0.5, 0.0]);
    }

    #[test]
    fn normalizes_tiny_negative_without_exceeding_cell_size() {
        let mut s = state([2, 0, 0], [-1e-20, 0.0, 32_769.5]);
        s.normalize_default().unwrap();
        assert_eq!(s.cell, [2, 0, 1]);
        assert_eq!(s.local[0], 0.0);
        assert_eq!(s.local[2], 1.5);
    }

    #[test]
    fn rejects_non_finite_and_cell_overflow() {
        let mut nan = state([0, 0, 0], [f64::NAN, 0.0, 0.0]);
        assert_eq!(
            nan.normalize_default(),
            Err(SpatialError::NonFiniteCoordinate)
        );

        let mut ovf = state([i64::MAX, 0, 0], [DEFAULT_CELL_SIZE_METERS, 0.0, 0.0]);
        assert_eq!(ovf.normalize_default(), Err(SpatialError::CellOverflow));
    }

    #[test]
    fn error_leaves_state_bitwise_unchanged() {
        let mut s = state([0, 0, 0], [40_000.0, 0.0, f64::NAN]);
        let orig_cell = s.cell;
        let orig_bits = [
            s.local[0].to_bits(),
            s.local[1].to_bits(),
            s.local[2].to_bits(),
        ];
        assert_eq!(
            s.normalize_default(),
            Err(SpatialError::NonFiniteCoordinate)
        );
        assert_eq!(s.cell, orig_cell);
        assert_eq!(
            [
                s.local[0].to_bits(),
                s.local[1].to_bits(),
                s.local[2].to_bits()
            ],
            orig_bits
        );
    }

    #[test]
    fn handles_exact_pow2_63_cell_shift_without_silent_saturation() {
        let two_63_cells = 2.0_f64.powi(63) * DEFAULT_CELL_SIZE_METERS;

        let mut ovf = state([0, 0, 0], [two_63_cells, 0.0, 0.0]);
        assert_eq!(ovf.normalize_default(), Err(SpatialError::CellOverflow));
        assert_eq!(ovf.cell, [0, 0, 0]);
        assert_eq!(ovf.local[0].to_bits(), two_63_cells.to_bits());

        let mut ok = state([-5, 0, 0], [two_63_cells, 0.0, 0.0]);
        ok.normalize_default().unwrap();
        assert_eq!(ok.cell, [i64::MAX - 4, 0, 0]);
        assert_eq!(ok.local, [0.0, 0.0, 0.0]);
    }

    fn normalize_reference(state: &mut SpatialState, cell_size: f64) -> Result<(), SpatialError> {
        const MAX_SHIFT_BOUND: f64 = 18_446_744_073_709_551_616.0;
        if !cell_size.is_finite() || cell_size <= 0.0 {
            return Err(SpatialError::InvalidCellSize);
        }
        let mut next_cell = state.cell;
        let mut next_local = state.local;
        for i in 0..3 {
            let x = next_local[i];
            if !x.is_finite() {
                return Err(SpatialError::NonFiniteCoordinate);
            }
            if (0.0..cell_size).contains(&x) {
                if x == 0.0 {
                    next_local[i] = 0.0;
                }
                continue;
            }
            let mut shift = (x / cell_size).floor();
            let mut rem = x - shift * cell_size;
            if rem >= cell_size {
                shift += 1.0;
                rem = 0.0;
            } else if rem < 0.0 {
                shift -= 1.0;
                rem += cell_size;
                if rem >= cell_size {
                    shift += 1.0;
                    rem = 0.0;
                }
            }
            if !shift.is_finite() || !(-MAX_SHIFT_BOUND..=MAX_SHIFT_BOUND).contains(&shift) {
                return Err(SpatialError::CellOverflow);
            }
            let sum = i128::from(next_cell[i])
                .checked_add(shift as i128)
                .ok_or(SpatialError::CellOverflow)?;
            next_cell[i] = i64::try_from(sum).map_err(|_| SpatialError::CellOverflow)?;
            next_local[i] = if rem == 0.0 { 0.0 } else { rem };
        }
        state.cell = next_cell;
        state.local = next_local;
        Ok(())
    }

    #[test]
    fn normalizes_negative_zero_to_positive_zero_on_fast_and_slow_paths() {
        let mut fast = state([0, 0, 0], [-0.0, 1.0, -0.0]);
        fast.normalize_default().unwrap();
        assert_eq!(fast.local[0].to_bits(), 0.0_f64.to_bits());
        assert_eq!(fast.local[1], 1.0);
        assert_eq!(fast.local[2].to_bits(), 0.0_f64.to_bits());

        let mut slow = state([0, 0, 0], [-DEFAULT_CELL_SIZE_METERS, -0.0, 40_000.0]);
        slow.normalize_default().unwrap();
        assert_eq!(slow.cell, [-1, 0, 1]);
        assert_eq!(slow.local[0].to_bits(), 0.0_f64.to_bits());
        assert_eq!(slow.local[1].to_bits(), 0.0_f64.to_bits());
        assert_eq!(slow.local[2], 40_000.0 - DEFAULT_CELL_SIZE_METERS);
    }

    #[test]
    fn overflow_on_axis_2_after_axis_0_change_is_atomic() {
        let mut s = state(
            [0, 0, i64::MAX],
            [40_000.0, -10.0, DEFAULT_CELL_SIZE_METERS],
        );
        let orig_cell = s.cell;
        let orig_bits = [
            s.local[0].to_bits(),
            s.local[1].to_bits(),
            s.local[2].to_bits(),
        ];
        assert_eq!(s.normalize_default(), Err(SpatialError::CellOverflow));
        assert_eq!(s.cell, orig_cell);
        assert_eq!(
            [
                s.local[0].to_bits(),
                s.local[1].to_bits(),
                s.local[2].to_bits()
            ],
            orig_bits
        );
    }

    #[test]
    fn invalid_cell_sizes_and_boundary_cases_match_reference() {
        for bad_cell in [0.0, -0.0, -1.0, f64::NAN, f64::INFINITY, f64::NEG_INFINITY] {
            let mut a = state([1, -2, 3], [10.0, 20.0, 30.0]);
            let mut b = a;
            assert_eq!(a.normalize(bad_cell), Err(SpatialError::InvalidCellSize));
            assert_eq!(
                normalize_reference(&mut b, bad_cell),
                Err(SpatialError::InvalidCellSize)
            );
            assert_eq!(a, b);
        }

        let c = DEFAULT_CELL_SIZE_METERS;
        let two_63 = 2.0_f64.powi(63) * c;
        let samples = [
            -0.0,
            0.0,
            -1e-20,
            1e-20,
            -c,
            c,
            f64::from_bits(c.to_bits() - 1),
            f64::from_bits((2.0 * c).to_bits() - 1),
            2.0 * c,
            -2.0 * c,
            10.5 * c + 12.25,
            -10.5 * c - 12.25,
            two_63,
            -two_63,
            f64::NAN,
            f64::INFINITY,
            f64::NEG_INFINITY,
        ];
        for &x in &samples {
            for &cell0 in &[0_i64, -5, i64::MAX, i64::MIN] {
                let mut a = state([cell0, 0, 0], [x, -0.0, 1.0]);
                let mut b = a;
                let ra = a.normalize_default();
                let rb = normalize_reference(&mut b, c);
                assert_eq!(ra, rb, "x={x}, cell0={cell0}");
                assert_eq!(a.cell, b.cell, "x={x}, cell0={cell0}");
                for i in 0..3 {
                    if a.local[i].is_nan() {
                        assert!(b.local[i].is_nan());
                    } else {
                        assert_eq!(
                            a.local[i].to_bits(),
                            b.local[i].to_bits(),
                            "axis {i}, x={x}, cell0={cell0}"
                        );
                    }
                }
            }
        }
    }

    #[test]
    fn k2_sequence_matches_reference_bitwise() {
        let mut seed = 0x1234_5678_9ABC_DEF0_u64;
        let mut next_f64 = || {
            seed ^= seed >> 12;
            seed ^= seed << 25;
            seed ^= seed >> 27;
            let v = seed.wrapping_mul(0x2545_F491_4F6C_DD1D);
            ((v >> 11) as f64) * (1.0 / ((1_u64 << 53) as f64))
        };

        let mut fast_states: Vec<SpatialState> = (0..128)
            .map(|_| {
                state(
                    [0, 0, 0],
                    [
                        (next_f64() - 0.5) * 80_000.0,
                        (next_f64() - 0.5) * 80_000.0,
                        (next_f64() - 0.5) * 80_000.0,
                    ],
                )
            })
            .collect();
        let mut ref_states = fast_states.clone();

        for i in 0..10_000 {
            let idx = i & 127;
            fast_states[idx].local[0] += 123.5;
            fast_states[idx].local[1] -= 45.25;
            fast_states[idx].normalize_default().unwrap();

            ref_states[idx].local[0] += 123.5;
            ref_states[idx].local[1] -= 45.25;
            normalize_reference(&mut ref_states[idx], DEFAULT_CELL_SIZE_METERS).unwrap();

            assert_eq!(fast_states[idx].cell, ref_states[idx].cell);
            for axis in 0..3 {
                assert_eq!(
                    fast_states[idx].local[axis].to_bits(),
                    ref_states[idx].local[axis].to_bits()
                );
            }
        }
    }
}
