//! ABI contract: pointers are borrowed exclusively for this call. The managed
//! owner checks lifetime and thread affinity. Validate lengths and strides here.
use super::*;
use bincode::Options;
use std::mem::{align_of, size_of};
const MAX_BYTES: usize = 256 * 1024 * 1024;
#[repr(C)]
pub struct Buffer {
    ptr: *mut u8,
    len: i32,
    stride: i32,
}
impl Buffer {
    fn check<T>(&self) -> Result<usize> {
        let n = self.len as usize;
        require(
            n <= MAX_BYTES / size_of::<T>()
                && self.stride as usize == size_of::<T>()
                && (n == 0 || (!self.ptr.is_null() && (self.ptr as usize) % align_of::<T>() == 0)),
        )?;
        Ok(n)
    }
    unsafe fn data<T>(&self) -> Result<&[T]> {
        let n = self.check::<T>()?;
        Ok(if n == 0 {
            &[]
        } else {
            std::slice::from_raw_parts(self.ptr.cast(), n)
        })
    }
    unsafe fn one<T>(&self) -> Result<&T> {
        let data = self.data::<T>()?;
        require(data.len() == 1)?;
        Ok(&data[0])
    }
    unsafe fn write<T: Copy>(&self, iter: impl ExactSizeIterator<Item = T>) -> Result<i32> {
        let cap = self.check::<T>()?;
        let n = iter.len();
        require(n <= i32::MAX as usize)?;
        // Report required capacity without writing a partial result.
        if n <= cap {
            for (i, v) in iter.enumerate() {
                self.ptr.cast::<T>().add(i).write(v);
            }
        }
        Ok(n as i32)
    }
    unsafe fn copy<T: Copy>(&self, x: &[T]) -> Result<i32> {
        let cap = self.check::<T>()?;
        require(x.len() <= i32::MAX as usize)?;
        if !x.is_empty() && x.len() <= cap {
            self.ptr
                .cast::<T>()
                .copy_from_nonoverlapping(x.as_ptr(), x.len());
        }
        Ok(x.len() as i32)
    }
}
impl Context {
    pub fn save(&mut self) -> Result {
        let v = &mut self.scratch.bytes;
        v.clear();
        v.extend_from_slice(&ABI.to_le_bytes());
        bincode::serialize_into(&mut *v, &self.state).map_err(|_| CORRUPT)?;
        require(v.len() <= MAX_BYTES - 32)?;
        let hash = blake3::hash(v);
        v.extend_from_slice(hash.as_bytes());
        Ok(())
    }
    // Local trusted checkpoints only. A digest detects corruption, not malicious input.
    pub fn restore(&mut self, bytes: &[u8]) -> Result {
        if bytes.len() < 36 || bytes.len() > MAX_BYTES || bytes[..4] != ABI.to_le_bytes() {
            return Err(CORRUPT);
        }
        let (payload, checksum) = bytes.split_at(bytes.len() - 32);
        if blake3::hash(payload).as_bytes() != checksum {
            return Err(CORRUPT);
        }
        let mut candidate: State = bincode::DefaultOptions::new()
            .with_fixint_encoding()
            .with_limit(MAX_BYTES as u64)
            .reject_trailing_bytes()
            .deserialize(&payload[4..])
            .map_err(|_| CORRUPT)?;
        candidate.init_runtime();
        self.state = candidate;
        self.scratch.events.0.get_mut().unwrap().clear();
        self.scratch.broken.clear();
        self.scratch.hits.clear();
        self.scratch.lines.0.clear();
        self.scratch.bytes.clear();
        self.scratch.body_list_dirty = true;
        Ok(())
    }
    unsafe fn call(
        &mut self,
        op: u32,
        id: u32,
        input: &Buffer,
        aux: &Buffer,
        out: &Buffer,
    ) -> Result<i32> {
        let s = &mut self.state;
        let x = &mut self.scratch;
        match op {
            1 => s.configure(*input.one()?)?,
            2 => {
                s.spawn(input.data()?)?;
                x.body_list_dirty = true;
            }
            3 => {
                s.remove(id)?;
                x.body_list_dirty = true;
            }
            4 => {
                let h = s.body(id)?;
                let c = input.one::<bodies::Shape>()?.build(id, aux.data()?)?;
                s.world.insert_collider(c, Some(h));
            }
            5 => {
                let h = s.body(id)?;
                let i = *input.one::<u32>()?;
                let c = *s.world.bodies[h]
                    .colliders()
                    .get(i as usize)
                    .ok_or(MISSING)?;
                if s.soft.contains_key(&id) {
                    return Err(INVALID);
                }
                s.world.remove_collider(c);
            }
            6 => s.joint(input.one()?)?,
            7 => s.remove_joint(id)?,
            8 => s.add_soft(input.one()?, aux.data()?)?,
            9 => s.cut(input.one()?, &x.events)?,
            10 => s.step(x, input.data()?)?,
            11 => {
                x.events.0.get_mut().unwrap().clear();
                s.world.detect_collisions(&Hooks, &x.events);
                // Rapier 0.36.1 CollisionPipeline consumes the modified list
                // without updating islands. Re-register each body for the next
                // physics tick, including soft frames. Do not wake sleepers.
                for _ in s.world.bodies.iter_mut() {}
            }
            12 => return out.copy(x.events.0.get_mut().unwrap()),
            13 => {
                if x.body_list_dirty {
                    x.body_list.clear();
                    x.body_list.extend(s.bodies.iter().map(|(&id, &h)| (id, h)));
                    x.body_list_dirty = false;
                }
                let cap = out.check::<Motion>()?;
                let n = x.body_list.len();
                require(n <= i32::MAX as usize)?;
                if n <= cap && n > 0 {
                    let dst = std::slice::from_raw_parts_mut(out.ptr.cast::<Motion>(), n);
                    let list = &x.body_list;
                    if n >= 1024 {
                        let pool = shared_pool();
                        if pool.current_num_threads() > 1 {
                            use rapier2d::rayon::prelude::*;
                            pool.install(|| {
                                dst.par_chunks_mut(256)
                                    .zip(list.par_chunks(256))
                                    .for_each(|(out_chunk, in_chunk)| {
                                        for (dst_m, &(bid, bh)) in
                                            out_chunk.iter_mut().zip(in_chunk)
                                        {
                                            *dst_m = s.motion_handle(bid, bh);
                                        }
                                    });
                            });
                            return Ok(n as i32);
                        }
                    }
                    for (dst_m, &(bid, bh)) in dst.iter_mut().zip(list.iter()) {
                        *dst_m = s.motion_handle(bid, bh);
                    }
                }
                return Ok(n as i32);
            }
            14 => return out.copy(&[s.motion(id)?]),
            15 => return out.copy(&[s.tick]),
            16 => {
                s.query(input.one()?, &mut x.hits)?;
                return out.copy(&x.hits);
            }
            17 => {
                x.lines.0.clear();
                s.world
                    .debug_render(&mut DebugRenderPipeline::default(), &mut x.lines);
                return out.copy(&x.lines.0);
            }
            18 => {
                return out.write(s.soft.iter().map(|(&id, &h)| {
                    let b = &s.world.soft_bodies[h];
                    SoftInfo {
                        id,
                        version: b.topology_version(),
                        count: b.num_particles() as u32,
                        edges: b.edges().len() as u32,
                        cells: b.cells().len() as u32,
                        boundary: b.boundary().len() as u32,
                        center: b.center_of_mass(),
                        mass: b.mass(),
                        volume: b.volume(),
                    }
                }))
            }
            19 => {
                let b = s.soft_ref(id)?;
                return out.write((0..b.num_particles()).map(|i| Particle {
                    pos: b.particle_position(i),
                    velocity: b.particle_velocity(i),
                }));
            }
            20 => return out.write(s.soft_ref(id)?.cells().iter().map(|c| c.vertices)),
            21 => return out.copy(s.soft_ref(id)?.boundary()),
            22 => return out.write(s.soft_ref(id)?.edges().iter().map(|e| e.vertices)),
            23 => {
                self.save()?;
                return Ok(self.scratch.bytes.len() as i32);
            }
            24 => return out.copy(&x.bytes),
            25 => self.restore(input.data()?)?,
            26 => {
                self.save()?;
                let bytes = &self.scratch.bytes;
                return out.copy(&bytes[bytes.len() - 32..]);
            }
            27 => {
                let h = *s.soft.get(&id).ok_or(MISSING)?;
                let p = input.data::<u32>()?;
                require(
                    !p.is_empty()
                        && p.windows(2).all(|a| a[0] < a[1])
                        && (*p.last().unwrap() as usize) < s.world.soft_bodies[h].num_particles(),
                )?;
                return Ok(s.world.add_soft_body_cluster(h, p).ok_or(INVALID)? as i32);
            }
            28 => {
                let h = *s.soft.get(&id).ok_or(MISSING)?;
                s.world
                    .remove_soft_body_cluster(h, *input.one()?)
                    .ok_or(MISSING)?;
            }
            29 => {
                let h = *s.soft.get(&id).ok_or(MISSING)?;
                let c = input.one::<Command>()?;
                let b = &mut s.world.soft_bodies[h];
                require(b.cluster(c.index).is_some() && valid(c.v) && finite(&[c.value]))?;
                match c.kind {
                    0 => b.enable_cluster_shape_matching(c.index, c.value > 0.),
                    1 => b.set_cluster_pinned(c.index, c.value > 0.),
                    2 if c.value >= 0. => b.set_cluster_stiffness_scale(c.index, c.value),
                    3 if c.value >= 0. => b.set_cluster_tear_resistance(c.index, c.value),
                    4 => b.set_cluster_kinematic_target(c.index, Pose::new(c.v, c.value)),
                    _ => return Err(INVALID),
                }
            }
            30 => {
                require(s.bodies.contains_key(&id))?;
                let c = input.one::<Command>()?;
                require(
                    c.index <= 7
                        && valid(c.v)
                        && finite(&[c.value])
                        && c.v.min_element() >= 0.
                        && c.value >= 0.,
                )?;
                if c.index == 0 {
                    s.controllers.remove(&id);
                } else {
                    let mask =
                        AxesMask::from_bits_retain(((c.index & 3) | ((c.index & 4) << 3)) as u8);
                    s.controllers.insert(
                        id,
                        rapier2d::control::PidController::new(c.v.x, c.v.y, c.value, mask),
                    );
                }
            }
            // The final buffer is a second read-only span for mesh topology.
            31 => s.add_soft_mesh(input.one()?, aux.data()?, out.data()?)?,
            32 => {
                let h = s.body(id)?;
                let children = aux.data::<bodies::Shape>()?;
                require(!children.is_empty() && children.len() <= 4096)?;
                let mut parts = Vec::with_capacity(children.len());
                for child in children {
                    require(
                        (1..=5).contains(&child.kind)
                            && valid(child.offset)
                            && finite(&[child.angle]),
                    )?;
                    parts.push((Pose::new(child.offset, child.angle), child.shape(&[])?));
                }
                let mut template = *input.one::<bodies::Shape>()?;
                template.kind = 1;
                template.radius = 1.;
                let mut collider = template.build(id, &[])?.build();
                collider.set_shape(SharedShape::compound(parts));
                s.world.insert_collider(collider, Some(h));
            }
            _ => return Err(INVALID),
        }
        Ok(0)
    }
}

#[no_mangle]
pub unsafe extern "C" fn ru_create(version: u32, settings: Buffer) -> *mut Context {
    catch_unwind(AssertUnwindSafe(|| {
        if version != ABI {
            return None;
        }
        let state = State::new(*settings.one().ok()?).ok()?;
        Some(Box::into_raw(Box::new(Context {
            state,
            scratch: Scratch::default(),
            poisoned: false,
        })))
    }))
    .ok()
    .flatten()
    .unwrap_or(std::ptr::null_mut())
}
#[no_mangle]
pub unsafe extern "C" fn ru_destroy(ptr: *mut Context) {
    if !ptr.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(ptr))));
    }
}
#[no_mangle]
pub unsafe extern "C" fn ru_call(
    ptr: *mut Context,
    op: u32,
    id: u32,
    input: Buffer,
    aux: Buffer,
    output: Buffer,
) -> i32 {
    let Some(ctx) = ptr.as_mut() else {
        return INVALID;
    };
    if ctx.poisoned {
        return PANIC;
    }
    let result = catch_unwind(AssertUnwindSafe(|| ctx.call(op, id, &input, &aux, &output)))
        .unwrap_or(Err(PANIC));
    if matches!(result, Err(PANIC | NUMERIC)) {
        ctx.poisoned = true;
    }
    result.unwrap_or_else(|e| e)
}
