//! History/stream keys and partial-order revision vectors
//! (`PE-001`, `PE-011`, `PE-013`, `C-04`, `INT-03`, `ADR-008`, `ADR-013`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §2.1 (MB:57-64), §5 C-04 (MB:216), §7 K1/K2 (MB:244-245).

use std::collections::BTreeMap;

/// Persistent logical world identifier (`PE-001`, MB §2.1 bod 1, §3.1).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct WorldId(pub u64);

/// Timeline branch identifier (`PE-001`, MB §2.1 bod 1, §3.1, §7 K2: `timeline_id ≡ BranchId`).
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

/// Per-stream revision prefix vector (`PE-011`, `C-04`, `ADR-013`, MB §2.1 bod 4).
///
/// Replaces any scalar global `world_revision` (MB §5 C-04). Absent streams default to `0`.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct RevisionVector {
    entries: BTreeMap<StreamKey, u64>,
}

impl RevisionVector {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn get(&self, stream: &StreamKey) -> u64 {
        self.entries.get(stream).copied().unwrap_or(0)
    }

    /// Advances `stream` to `rev` if `rev > current`, returning `false` on regression.
    pub fn advance(&mut self, stream: StreamKey, rev: u64) -> bool {
        let cur = self.get(&stream);
        if rev < cur {
            return false;
        }
        if rev > 0 {
            self.entries.insert(stream, rev);
        }
        true
    }

    /// Computes the component-wise maximum (join) of two revision vectors (`PE-011`, `C-04`).
    pub fn merge(&self, other: &Self) -> Self {
        let mut merged = self.clone();
        for (&k, &v) in &other.entries {
            let cur = merged.get(&k);
            if v > cur && v > 0 {
                merged.entries.insert(k, v);
            }
        }
        merged
    }

    /// Compares two revision vectors under the component-wise partial order (`PE-011`, `C-04`).
    pub fn compare(&self, other: &Self) -> RevisionOrder {
        let mut less = false;
        let mut greater = false;
        for (k, &a) in &self.entries {
            let b = other.get(k);
            if a < b {
                less = true;
            } else if a > b {
                greater = true;
            }
        }
        for (k, &b) in &other.entries {
            if !self.entries.contains_key(k) && b > 0 {
                less = true;
            }
        }
        match (less, greater) {
            (false, false) => RevisionOrder::Equal,
            (true, false) => RevisionOrder::Before,
            (false, true) => RevisionOrder::After,
            (true, true) => RevisionOrder::Concurrent,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn stream(id: u64) -> StreamKey {
        StreamKey {
            history: HistoryKey {
                world_id: WorldId(1),
                branch_id: BranchId(0),
            },
            kind: AuthorityKind::Region,
            authority_id: AuthorityId(id),
            generation: StreamGeneration(1),
        }
    }

    #[test]
    fn partial_order_detects_equal_before_after_and_concurrent() {
        let s1 = stream(1);
        let s2 = stream(2);

        let mut a = RevisionVector::new();
        let mut b = RevisionVector::new();
        assert_eq!(a.compare(&b), RevisionOrder::Equal);

        assert!(a.advance(s1, 1));
        assert_eq!(a.compare(&b), RevisionOrder::After);
        assert_eq!(b.compare(&a), RevisionOrder::Before);

        assert!(b.advance(s2, 1));
        assert_eq!(a.compare(&b), RevisionOrder::Concurrent);

        let joined = a.merge(&b);
        assert_eq!(joined.compare(&a), RevisionOrder::After);
        assert_eq!(joined.compare(&b), RevisionOrder::After);
        assert!(!a.advance(s1, 0));
    }
}
