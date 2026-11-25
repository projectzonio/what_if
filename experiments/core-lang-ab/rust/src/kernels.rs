#![forbid(unsafe_code)]

use whatif_identity::EntityGeneration;
use whatif_revision::{
    AuthorityId, AuthorityKind, BranchId, HistoryKey, StreamGeneration, StreamKey, WorldId,
};
use whatif_spatial::{AnchorId, FrameId, SpatialState, DEFAULT_CELL_SIZE_METERS};
use whatif_time::{WorldDuration, WorldInstant};

use crate::sim::{SectorData, SimWorld, XorShift64Star};

pub fn kernel_k1_time() -> u64 {
    let mut t = WorldInstant::EPOCH;
    let dt = WorldDuration::from_hz_step(60).unwrap();
    for _ in 0..10_000_000 {
        t = t.checked_add(std::hint::black_box(dt)).unwrap();
    }
    let (hi, lo) = t.to_hi_lo();
    (hi as u64) ^ lo
}

pub fn kernel_k2_normalize() -> u64 {
    let mut rng = XorShift64Star::new(0x1234_5678_9ABC_DEF0);
    let mut states: Vec<SpatialState> = (0..1024)
        .map(|_| SpatialState {
            frame_id: FrameId(1),
            anchor_id: AnchorId(1),
            cell: [0, 0, 0],
            local: [
                (rng.next_f64() - 0.5) * 80_000.0,
                (rng.next_f64() - 0.5) * 80_000.0,
                (rng.next_f64() - 0.5) * 80_000.0,
            ],
        })
        .collect();

    let mut acc: u64 = 0;
    for i in 0..10_000_000 {
        let idx = i & 1023;
        let mut s = states[idx];
        s.local[0] += 123.5;
        s.local[1] -= 45.25;
        s.normalize(DEFAULT_CELL_SIZE_METERS).unwrap();
        states[idx] = s;
        acc ^= (s.cell[0] as u64).wrapping_add(s.local[0].to_bits());
    }
    acc
}

#[derive(Clone)]
struct SortedRevVec {
    entries: Vec<(StreamKey, u64)>,
}

impl SortedRevVec {
    fn new() -> Self {
        Self { entries: Vec::with_capacity(64) }
    }

    fn advance(&mut self, k: StreamKey, rev: u64) -> bool {
        match self.entries.binary_search_by_key(&k, |e| e.0) {
            Ok(i) => {
                if rev < self.entries[i].1 {
                    return false;
                }
                self.entries[i].1 = rev;
                true
            }
            Err(i) => {
                self.entries.insert(i, (k, rev));
                true
            }
        }
    }

    fn covers(&self, req: &Self) -> bool {
        let mut i = 0;
        let mut j = 0;
        while j < req.entries.len() {
            let (rk, rv) = req.entries[j];
            while i < self.entries.len() && self.entries[i].0 < rk {
                i += 1;
            }
            if i == self.entries.len() || self.entries[i].0 != rk || self.entries[i].1 < rv {
                return false;
            }
            j += 1;
        }
        true
    }
}

pub fn kernel_k3_revision_64() -> u64 {
    let streams: Vec<StreamKey> = (0..64)
        .map(|i| StreamKey {
            history: HistoryKey { world_id: WorldId(1), branch_id: BranchId(0) },
            kind: AuthorityKind::Region,
            authority_id: AuthorityId(i),
            generation: StreamGeneration(1),
        })
        .collect();

    let mut a = SortedRevVec::new();
    let mut b = SortedRevVec::new();
    for (i, &s) in streams.iter().enumerate() {
        a.advance(s, (i as u64) + 1);
        b.advance(s, i as u64);
    }

    let mut acc: u64 = 0;
    for iter in 0..200_000_u64 {
        let idx = (iter & 63) as usize;
        a.advance(streams[idx], iter + 65);
        if (iter & 1) == 0 {
            b.advance(streams[idx], iter + 64);
        }
        if a.covers(&b) {
            acc = acc.wrapping_add(1);
        }
    }
    acc ^ a.entries[0].1
}

pub fn kernel_k4_island(sector: &SectorData) -> u64 {
    let mut world = SimWorld::new(0xBEEF_CAFE_1234_5678, sector);
    for _ in 0..60 {
        world.step_physics(sector);
    }
    world.checksum()
}

pub fn kernel_k6_soa_1m() -> u64 {
    const N: usize = 1_000_000;
    let mut gens = vec![EntityGeneration(1); N];
    let mut val = vec![1.0_f64; N];
    let mut rng = XorShift64Star::new(0xFACE_B00C_0000_0001);

    let mut acc: u64 = 0;
    for step in 0..N {
        let idx = (rng.next_u64() as usize) % N;
        let expected = EntityGeneration(1_u64 + ((step & 1) as u64));
        if gens[idx] == expected {
            val[idx] += 0.25;
            gens[idx] = gens[idx].checked_next().unwrap();
            acc = acc.wrapping_add(val[idx].to_bits());
        }
    }
    acc
}
