#![forbid(unsafe_code)]

use whatif_revision::{
    AuthorityId, AuthorityKind, BranchId, HistoryKey, RevisionVector, StreamGeneration, StreamKey,
    WorldId,
};
use whatif_spatial::{DEFAULT_CELL_SIZE_METERS, AnchorId, FrameId, SpatialState};
use whatif_time::{WorldDuration, WorldInstant};

pub const SPHERE_COUNT: usize = 4096;
pub const SECTOR_VERTS: usize = 65;
pub const SECTOR_COUNT: usize = SECTOR_VERTS * SECTOR_VERTS; // 4225
pub const GRID_DIM: usize = 64;
pub const GRID_CELLS: usize = GRID_DIM * GRID_DIM; // 4096
pub const IMPULSE_ITERS: usize = 8;

#[derive(Clone)]
pub struct SectorData {
    pub version: u64,
    pub hash: u64,
    pub x0: f64,
    pub z0: f64,
    pub inv_dx: f64,
    pub inv_dz: f64,
    pub heights: Vec<f64>,
}

impl SectorData {
    pub fn compute_hash(heights: &[f64]) -> u64 {
        let mut h: u64 = 0xcbf29ce484222325;
        for &v in heights {
            let bits = v.to_bits();
            for b in bits.to_le_bytes() {
                h ^= b as u64;
                h = h.wrapping_mul(0x100000001b3);
            }
        }
        h
    }

    pub fn verify_hash(&self) -> bool {
        self.heights.len() == SECTOR_COUNT && Self::compute_hash(&self.heights) == self.hash
    }

    #[inline]
    pub fn sample_height(&self, x: f64, z: f64) -> f64 {
        let u = ((x - self.x0) * self.inv_dx).clamp(0.0, 63.999999);
        let v = ((z - self.z0) * self.inv_dz).clamp(0.0, 63.999999);
        let ix = u as usize;
        let iz = v as usize;
        let fx = u - ix as f64;
        let fz = v - iz as f64;
        let row0 = iz * SECTOR_VERTS + ix;
        let row1 = row0 + SECTOR_VERTS;
        let h00 = self.heights[row0];
        let h10 = self.heights[row0 + 1];
        let h01 = self.heights[row1];
        let h11 = self.heights[row1 + 1];
        let hx0 = h00 + (h10 - h00) * fx;
        let hx1 = h01 + (h11 - h01) * fx;
        hx0 + (hx1 - hx0) * fz
    }
}

pub struct XorShift64Star {
    state: u64,
}

impl XorShift64Star {
    pub fn new(seed: u64) -> Self {
        Self { state: if seed == 0 { 0x9E3779B97F4A7C15 } else { seed } }
    }

    #[inline]
    pub fn next_u64(&mut self) -> u64 {
        let mut x = self.state;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        self.state = x;
        x.wrapping_mul(0x2545F4914F6CDD1D)
    }

    #[inline]
    pub fn next_f64(&mut self) -> f64 {
        (self.next_u64() >> 11) as f64 * (1.0 / 9007199254740992.0)
    }
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct SnapshotState {
    pub px: f32,
    pub py: f32,
    pub pz: f32,
    pub rx: f32,
    pub ry: f32,
    pub rz: f32,
    pub rw: f32,
}

pub struct SimWorld {
    pub px: Vec<f64>,
    pub py: Vec<f64>,
    pub pz: Vec<f64>,
    pub vx: Vec<f64>,
    pub vy: Vec<f64>,
    pub vz: Vec<f64>,
    pub cell_x: Vec<i64>,
    pub cell_y: Vec<i64>,
    pub cell_z: Vec<i64>,
    pub rx: Vec<f64>,
    pub ry: Vec<f64>,
    pub rz: Vec<f64>,
    pub rw: Vec<f64>,
    pub radius: Vec<f64>,
    pub grid_head: Vec<i32>,
    pub grid_next: Vec<i32>,
    pub snapshot: Vec<SnapshotState>,
    pub instant: WorldInstant,
    pub step_dt: WorldDuration,
    pub revision: RevisionVector,
    pub stream: StreamKey,
    pub tick: u64,
}

impl SimWorld {
    pub fn new(seed: u64, sector: &SectorData) -> Self {
        let mut rng = XorShift64Star::new(seed);
        let span_x = 64.0 / sector.inv_dx;
        let span_z = 64.0 / sector.inv_dz;

        let mut px = Vec::with_capacity(SPHERE_COUNT);
        let mut py = Vec::with_capacity(SPHERE_COUNT);
        let mut pz = Vec::with_capacity(SPHERE_COUNT);
        let mut vx = Vec::with_capacity(SPHERE_COUNT);
        let mut vy = Vec::with_capacity(SPHERE_COUNT);
        let mut vz = Vec::with_capacity(SPHERE_COUNT);
        let mut radius = Vec::with_capacity(SPHERE_COUNT);

        for _ in 0..SPHERE_COUNT {
            let x = sector.x0 + 2.0 + rng.next_f64() * (span_x - 4.0);
            let z = sector.z0 + 2.0 + rng.next_f64() * (span_z - 4.0);
            let h = sector.sample_height(x, z);
            let y = h + 2.0 + rng.next_f64() * 8.0;
            px.push(x);
            py.push(y);
            pz.push(z);
            vx.push((rng.next_f64() - 0.5) * 4.0);
            vy.push(0.0);
            vz.push((rng.next_f64() - 0.5) * 4.0);
            radius.push(0.5 + rng.next_f64() * 0.5);
        }

        let stream = StreamKey {
            history: HistoryKey {
                world_id: WorldId(1),
                branch_id: BranchId(0),
            },
            kind: AuthorityKind::Region,
            authority_id: AuthorityId(1),
            generation: StreamGeneration(1),
        };
        let mut revision = RevisionVector::new();
        revision.advance(stream, 0);

        Self {
            px,
            py,
            pz,
            vx,
            vy,
            vz,
            cell_x: vec![0; SPHERE_COUNT],
            cell_y: vec![0; SPHERE_COUNT],
            cell_z: vec![0; SPHERE_COUNT],
            rx: vec![0.0; SPHERE_COUNT],
            ry: vec![0.0; SPHERE_COUNT],
            rz: vec![0.0; SPHERE_COUNT],
            rw: vec![1.0; SPHERE_COUNT],
            radius,
            grid_head: vec![-1; GRID_CELLS],
            grid_next: vec![-1; SPHERE_COUNT],
            snapshot: vec![SnapshotState::default(); SPHERE_COUNT],
            instant: WorldInstant::EPOCH,
            step_dt: WorldDuration::from_hz_step(60).unwrap(),
            revision,
            stream,
            tick: 0,
        }
    }

    pub fn step_physics(&mut self, sector: &SectorData) {
        const DT: f64 = 1.0 / 60.0;
        const GRAVITY: f64 = 9.81;

        for i in 0..SPHERE_COUNT {
            self.vy[i] -= GRAVITY * DT;
            self.px[i] += self.vx[i] * DT;
            self.py[i] += self.vy[i] * DT;
            self.pz[i] += self.vz[i] * DT;

            let h = sector.sample_height(self.px[i], self.pz[i]);
            let r = self.radius[i];
            if self.py[i] - r < h {
                self.py[i] = h + r;
                if self.vy[i] < 0.0 {
                    self.vy[i] = -0.35 * self.vy[i];
                }
            }
        }

        let cell_inv_x = sector.inv_dx * ((GRID_DIM as f64) / 64.0);
        let cell_inv_z = sector.inv_dz * ((GRID_DIM as f64) / 64.0);

        self.grid_head.fill(-1);
        for i in 0..SPHERE_COUNT {
            let cx = ((self.px[i] - sector.x0) * cell_inv_x).clamp(0.0, (GRID_DIM - 1) as f64) as usize;
            let cz = ((self.pz[i] - sector.z0) * cell_inv_z).clamp(0.0, (GRID_DIM - 1) as f64) as usize;
            let cell = cz * GRID_DIM + cx;
            self.grid_next[i] = self.grid_head[cell];
            self.grid_head[cell] = i as i32;
        }

        for _ in 0..IMPULSE_ITERS {
            for i in 0..SPHERE_COUNT {
                let cx = ((self.px[i] - sector.x0) * cell_inv_x).clamp(0.0, (GRID_DIM - 1) as f64) as isize;
                let cz = ((self.pz[i] - sector.z0) * cell_inv_z).clamp(0.0, (GRID_DIM - 1) as f64) as isize;
                let min_cx = (cx - 1).max(0) as usize;
                let max_cx = (cx + 1).min((GRID_DIM - 1) as isize) as usize;
                let min_cz = (cz - 1).max(0) as usize;
                let max_cz = (cz + 1).min((GRID_DIM - 1) as isize) as usize;

                for nz in min_cz..=max_cz {
                    for nx in min_cx..=max_cx {
                        let mut j_idx = self.grid_head[nz * GRID_DIM + nx];
                        while j_idx >= 0 {
                            let j = j_idx as usize;
                            j_idx = self.grid_next[j];
                            if j <= i {
                                continue;
                            }
                            let dx = self.px[j] - self.px[i];
                            let dy = self.py[j] - self.py[i];
                            let dz = self.pz[j] - self.pz[i];
                            let min_d = self.radius[i] + self.radius[j];
                            let dist_sq = dx * dx + dy * dy + dz * dz;
                            if dist_sq < min_d * min_d && dist_sq > 1e-18 {
                                let dist = dist_sq.sqrt();
                                let nx_v = dx / dist;
                                let ny_v = dy / dist;
                                let nz_v = dz / dist;
                                let pen = 0.5 * (min_d - dist);
                                self.px[i] -= nx_v * pen;
                                self.py[i] -= ny_v * pen;
                                self.pz[i] -= nz_v * pen;
                                self.px[j] += nx_v * pen;
                                self.py[j] += ny_v * pen;
                                self.pz[j] += nz_v * pen;

                                let rvx = self.vx[j] - self.vx[i];
                                let rvy = self.vy[j] - self.vy[i];
                                let rvz = self.vz[j] - self.vz[i];
                                let vn = rvx * nx_v + rvy * ny_v + rvz * nz_v;
                                if vn < 0.0 {
                                    let imp = -0.75 * vn;
                                    self.vx[i] -= imp * nx_v;
                                    self.vy[i] -= imp * ny_v;
                                    self.vz[i] -= imp * nz_v;
                                    self.vx[j] += imp * nx_v;
                                    self.vy[j] += imp * ny_v;
                                    self.vz[j] += imp * nz_v;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    pub fn tick_authority(&mut self, sector: &SectorData, verify_sector: bool) {
        if verify_sector {
            assert!(sector.verify_hash(), "sector hash mismatch");
        }
        self.step_physics(sector);
        self.instant = self.instant.checked_add(self.step_dt).unwrap();

        for i in 0..SPHERE_COUNT {
            let mut st = SpatialState {
                frame_id: FrameId(1),
                anchor_id: AnchorId(1),
                cell: [self.cell_x[i], self.cell_y[i], self.cell_z[i]],
                local: [self.px[i], self.py[i], self.pz[i]],
            };
            st.normalize(DEFAULT_CELL_SIZE_METERS).unwrap();
            self.cell_x[i] = st.cell[0];
            self.cell_y[i] = st.cell[1];
            self.cell_z[i] = st.cell[2];
            self.px[i] = st.local[0];
            self.py[i] = st.local[1];
            self.pz[i] = st.local[2];

            self.snapshot[i] = SnapshotState {
                px: self.px[i] as f32,
                py: self.py[i] as f32,
                pz: self.pz[i] as f32,
                rx: self.rx[i] as f32,
                ry: self.ry[i] as f32,
                rz: self.rz[i] as f32,
                rw: self.rw[i] as f32,
            };
        }

        self.tick += 1;
        self.revision.advance(self.stream, self.tick);
    }

    pub fn checksum(&self) -> u64 {
        let mut h: u64 = 0xcbf29ce484222325;
        for i in 0..SPHERE_COUNT {
            for v in [self.px[i], self.py[i], self.pz[i], self.vx[i], self.vy[i], self.vz[i]] {
                for b in v.to_bits().to_le_bytes() {
                    h ^= b as u64;
                    h = h.wrapping_mul(0x100000001b3);
                }
            }
        }
        let (hi, lo) = self.instant.to_hi_lo();
        for b in hi.to_le_bytes() {
            h ^= b as u64;
            h = h.wrapping_mul(0x100000001b3);
        }
        for b in lo.to_le_bytes() {
            h ^= b as u64;
            h = h.wrapping_mul(0x100000001b3);
        }
        h ^= self.revision.get(&self.stream).unwrap_or(0);
        h.wrapping_mul(0x100000001b3)
    }
}
