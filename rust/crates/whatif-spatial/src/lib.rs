//! Canonical spatial state contracts (`PE-004`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §3.2 (MB:94-99).

/// Proposed cell edge length in metres: `2^15 m = 32_768.0 m` (`PE-004`, MB §3.2).
///
/// Proposal, unmeasured (validation parameter `OQ-05`).
pub const DEFAULT_CELL_SIZE_METERS: f64 = 32_768.0;

/// Reference frame identifier (`PE-004`, MB §3.2).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct FrameId(pub u64);

/// Spatial anchor identifier within a reference frame (`PE-004`, MB §3.2).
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
    pub fn normalize(&mut self, cell_size: f64) -> Result<(), SpatialError> {
        if !cell_size.is_finite() || cell_size <= 0.0 {
            return Err(SpatialError::InvalidCellSize);
        }
        for i in 0..3 {
            let x = self.local[i];
            if !x.is_finite() {
                return Err(SpatialError::NonFiniteCoordinate);
            }
            if (0.0..cell_size).contains(&x) {
                if x == 0.0 {
                    self.local[i] = 0.0;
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
            if !shift.is_finite() || shift < i64::MIN as f64 || shift > i64::MAX as f64 {
                return Err(SpatialError::CellOverflow);
            }
            self.cell[i] = self.cell[i]
                .checked_add(shift as i64)
                .ok_or(SpatialError::CellOverflow)?;
            self.local[i] = if rem == 0.0 { 0.0 } else { rem };
        }
        Ok(())
    }

    /// Normalizes `local` using [`DEFAULT_CELL_SIZE_METERS`] (`PE-004`).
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
        let mut s = state([0, 0, 0], [DEFAULT_CELL_SIZE_METERS, -0.5, -DEFAULT_CELL_SIZE_METERS]);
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
        assert_eq!(nan.normalize_default(), Err(SpatialError::NonFiniteCoordinate));

        let mut ovf = state([i64::MAX, 0, 0], [DEFAULT_CELL_SIZE_METERS, 0.0, 0.0]);
        assert_eq!(ovf.normalize_default(), Err(SpatialError::CellOverflow));
    }
}
