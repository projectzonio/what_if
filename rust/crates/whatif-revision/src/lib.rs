//! History/stream keys and partial-order revision vectors
//! (`PE-001`, `PE-011`, `PE-013`, `C-04`, `INT-03`, `ADR-008`, `ADR-013`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §2.1 (MB:57-64), §5 C-04 (MB:216), §7 K1/K2 (MB:244-245).

use std::collections::BTreeMap;

/// Persistent logical world identifier (`PE-001`, MB §2.1 bod 1, §3.1).
///
/// Width (`u64`) is a proposal; format/generator remains open (`B4:60`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct WorldId(pub u64);

/// Timeline branch identifier (`PE-001`, MB §2.1 bod 1, §3.1, §7 K2: `timeline_id ≡ BranchId`).
///
/// Width (`u64`) is a proposal; format/generator remains open (`B4:60`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct BranchId(pub u64);

/// Authoritative history key `(WorldId, BranchId)` (`PE-013`, `ADR-008`, MB §2.1 bod 1, §7 K2).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct HistoryKey {
    pub world_id: WorldId,
    pub branch_id: BranchId,
}

/// Authority stream category (`PE-013`, `ADR-008`, MB §2.1 bod 2).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub enum AuthorityKind {
    Region,
    Island,
    Domain,
    Control,
}

/// Authority unit identifier within a stream (`PE-013`, MB §2.1 bod 2).
///
/// Width (`u64`) is a proposal; format/generator remains open (`B4:60`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct AuthorityId(pub u64);

/// Stream lifetime generation (`PE-013`, `ADR-008`, MB §2.1 bod 2, §7 K1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct StreamGeneration(pub u64);

/// Authoritative stream key `(HistoryKey, AuthorityKind, AuthorityId, StreamGeneration)`
/// (`PE-013`, `ADR-008`, MB §2.1 bod 2, §7 K1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct StreamKey {
    pub history: HistoryKey,
    pub kind: AuthorityKind,
    pub authority_id: AuthorityId,
    pub generation: StreamGeneration,
}

/// Partial-order comparison outcome between two [`RevisionVector`] values (`PE-011`, `C-04`, `ADR-013`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RevisionOrder {
    Equal,
    Before,
    After,
    Concurrent,
}

/// Per-stream revision prefix vector (`PE-011`, `C-04`, `ADR-013`, MB §2.1 bod 4, `B3:14`).
///
/// Replaces any scalar global `world_revision` (MB §5 C-04). Absent components mean unproven
/// coverage rather than `0` (`architecture/blockers/B3-mutation-activation.md` `B3:14`).
/// Projection versions by scope (`B3:14`) are not yet carried by this type.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct RevisionVector {
    entries: BTreeMap<StreamKey, u64>,
}

impl RevisionVector {
    pub fn new() -> Self {
        Self::default()
    }

    /// Returns the recorded prefix revision for `stream`, or `None` if coverage is absent (`B3:14`).
    pub fn get(&self, stream: &StreamKey) -> Option<u64> {
        self.entries.get(stream).copied()
    }

    /// Advances `stream` to `rev` when `rev >= current` (storing `0` if absent), returning `false` only on regression.
    ///
    /// Caller guarantees a contiguous prefix; gaps are guarded by the journal (`B2`).
    pub fn advance(&mut self, stream: StreamKey, rev: u64) -> bool {
        if self.entries.get(&stream).is_some_and(|&cur| rev < cur) {
            return false;
        }
        self.entries.insert(stream, rev);
        true
    }

    /// Returns `true` iff every component in `required` is present in `self` with `self[k] >= required[k]` (`B3:14`).
    pub fn covers(&self, required: &Self) -> bool {
        required
            .entries
            .iter()
            .all(|(k, &req_v)| self.entries.get(k).is_some_and(|&v| v >= req_v))
    }

    /// Computes the component-wise maximum (join) over the union of keys (`PE-011`, `C-04`).
    pub fn merge(&self, other: &Self) -> Self {
        let mut merged = self.clone();
        for (&k, &v) in &other.entries {
            merged
                .entries
                .entry(k)
                .and_modify(|cur| {
                    if v > *cur {
                        *cur = v;
                    }
                })
                .or_insert(v);
        }
        merged
    }

    /// Compares two revision vectors via mutual [`Self::covers`] (`PE-011`, `C-04`, `B3:14`).
    ///
    /// `Concurrent` includes incomparable vectors due to unproven (absent) coverage.
    pub fn compare(&self, other: &Self) -> RevisionOrder {
        match (self.covers(other), other.covers(self)) {
            (true, true) => RevisionOrder::Equal,
            (true, false) => RevisionOrder::After,
            (false, true) => RevisionOrder::Before,
            (false, false) => RevisionOrder::Concurrent,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn stream_with_gen(id: u64, generation: u64) -> StreamKey {
        StreamKey {
            history: HistoryKey {
                world_id: WorldId(1),
                branch_id: BranchId(0),
            },
            kind: AuthorityKind::Region,
            authority_id: AuthorityId(id),
            generation: StreamGeneration(generation),
        }
    }

    fn stream(id: u64) -> StreamKey {
        stream_with_gen(id, 1)
    }

    #[test]
    fn partial_order_detects_equal_before_after_and_concurrent() {
        let s1 = stream(1);
        let s2 = stream(2);

        let mut a = RevisionVector::new();
        let mut b = RevisionVector::new();
        assert_eq!(a.compare(&b), RevisionOrder::Equal);
        assert_eq!(a.get(&s1), None);

        assert!(a.advance(s1, 1));
        assert_eq!(a.get(&s1), Some(1));
        assert_eq!(a.compare(&b), RevisionOrder::After);
        assert_eq!(b.compare(&a), RevisionOrder::Before);

        assert!(b.advance(s2, 1));
        assert_eq!(a.compare(&b), RevisionOrder::Concurrent);

        let joined = a.merge(&b);
        assert_eq!(joined.compare(&a), RevisionOrder::After);
        assert_eq!(joined.compare(&b), RevisionOrder::After);
        assert!(a.advance(s1, 1));
        assert!(!a.advance(s1, 0));
    }

    #[test]
    fn absent_coverage_is_not_zero_and_different_generation_does_not_cover() {
        let s1 = stream(1);
        let s2 = stream(2);
        let s1_gen2 = stream_with_gen(1, 2);

        let empty = RevisionVector::new();
        let mut zero_s1 = RevisionVector::new();
        assert!(zero_s1.advance(s1, 0));
        assert_eq!(zero_s1.get(&s1), Some(0));
        assert_eq!(empty.compare(&zero_s1), RevisionOrder::Before);
        assert_eq!(zero_s1.compare(&empty), RevisionOrder::After);
        assert!(!empty.covers(&zero_s1));
        assert!(zero_s1.covers(&empty));

        let mut v1 = RevisionVector::new();
        assert!(v1.advance(s1, 5));
        let mut v2 = RevisionVector::new();
        assert!(v2.advance(s2, 1));
        assert_eq!(v1.compare(&v2), RevisionOrder::Concurrent);
        assert!(!v1.covers(&v2));

        let mut v1_gen2 = RevisionVector::new();
        assert!(v1_gen2.advance(s1_gen2, 5));
        assert!(!v1_gen2.covers(&v1));
        assert_eq!(v1_gen2.compare(&v1), RevisionOrder::Concurrent);

        let merged = empty.merge(&zero_s1);
        assert_eq!(merged.get(&s1), Some(0));
    }
}
