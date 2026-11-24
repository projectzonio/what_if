//! Persistent entity identity, ownership fencing, and state version types
//! (`PE-006`, `PE-007`, `PE-008`, `PE-011`, `PE-017`, `C-01`, `C-04`, `INT-06`, `ADR-005`).
//!
//! Reference: `architecture/MASTER_BASELINE.md` §2.1 (MB:59-64), §3.5 (MB:117-121).

/// Persistent logical entity identifier (`PE-007`, `ADR-005`, MB §3.5).
///
/// Format/generator remains open (`B4:60`, `ADR-005`).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct EntityId(pub u128);

/// Entity transfer generation fencing token (`PE-007`, `C-01`, MB §2.1 bod 3).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct EntityGeneration(pub u64);

/// Dynamic physical/component state version (`PE-008`, `C-04`, MB §2.1 bod 4, §3.5).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct StateVersion(pub u64);

/// Structural world mutation revision (`PE-008`, `PE-011`, `C-04`, MB §2.1 bod 4).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct StructureRevision(pub u64);

/// Region ownership fencing epoch (`PE-006`, `C-01`, MB §2.1 bod 3).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct OwnerEpoch(pub u64);

/// Physical island grant generation (`PE-006`, `PE-017`, `C-01`, MB §2.1 bod 3, §7 K3).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct IslandGeneration(pub u64);

/// Physical island authority fencing epoch (`PE-006`, `PE-017`, `C-01`, MB §2.1 bod 3).
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash, Default)]
pub struct AuthorityEpoch(pub u64);

macro_rules! impl_checked_next {
    ($($ty:ident),+ $(,)?) => {
        $(
            impl $ty {
                /// Returns the next monotonic value or `None` on `u64::MAX` overflow.
                #[inline]
                pub const fn checked_next(self) -> Option<Self> {
                    match self.0.checked_add(1) {
                        Some(v) => Some(Self(v)),
                        None => None,
                    }
                }
            }
        )+
    };
}

impl_checked_next!(
    EntityGeneration,
    StateVersion,
    StructureRevision,
    OwnerEpoch,
    IslandGeneration,
    AuthorityEpoch,
);

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn fencing_and_version_tokens_increment_checked() {
        assert_eq!(OwnerEpoch(0).checked_next(), Some(OwnerEpoch(1)));
        assert_eq!(OwnerEpoch(u64::MAX).checked_next(), None);
        assert_eq!(EntityGeneration(4).checked_next(), Some(EntityGeneration(5)));
        assert_eq!(StateVersion(9).checked_next(), Some(StateVersion(10)));
        assert_eq!(StructureRevision(u64::MAX).checked_next(), None);
        assert_eq!(IslandGeneration(1).checked_next(), Some(IslandGeneration(2)));
        assert_eq!(AuthorityEpoch(2).checked_next(), Some(AuthorityEpoch(3)));
        assert_ne!(EntityId(1), EntityId(2));
    }
}
