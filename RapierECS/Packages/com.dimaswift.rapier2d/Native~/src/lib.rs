//! Single-owner Rapier worlds. FFI data uses only 32-bit scalars and pairs.
//! No managed callbacks, no pointers to engine-owned collections escape a call.
use rapier2d::prelude::*;
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::sync::{Arc, Mutex, OnceLock};

fn worker_count() -> usize {
    #[cfg(target_os = "macos")]
    {
        extern "C" {
            fn sysctlbyname(
                name: *const std::ffi::c_char,
                oldp: *mut std::ffi::c_void,
                oldlenp: *mut usize,
                newp: *mut std::ffi::c_void,
                newlen: usize,
            ) -> i32;
        }
        let mut val: u32 = 0;
        let mut size = std::mem::size_of::<u32>();
        let rc = unsafe {
            sysctlbyname(
                c"hw.perflevel0.physicalcpu".as_ptr(),
                (&mut val as *mut u32).cast(),
                &mut size,
                std::ptr::null_mut(),
                0,
            )
        };
        if rc == 0 && val > 0 {
            return (val as usize).min(4);
        }
    }
    std::thread::available_parallelism()
        .map(|n| n.get().min(4))
        .unwrap_or(1)
}

pub(crate) fn shared_pool() -> Arc<rapier2d::rayon::ThreadPool> {
    static POOL: OnceLock<Arc<rapier2d::rayon::ThreadPool>> = OnceLock::new();
    POOL.get_or_init(|| {
        let threads = std::env::var("RAPIER_THREADS")
            .ok()
            .and_then(|s| s.parse::<usize>().ok())
            .filter(|&n| n >= 1)
            .unwrap_or_else(worker_count);
        Arc::new(
            rapier2d::rayon::ThreadPoolBuilder::new()
                .num_threads(threads)
                .thread_name(|i| format!("rapier-worker-{i}"))
                .start_handler(|_| {
                    #[cfg(target_os = "macos")]
                    unsafe {
                        extern "C" {
                            fn pthread_set_qos_class_self_np(
                                qos_class: u32,
                                relative_priority: i32,
                            ) -> i32;
                        }
                        // QOS_CLASS_USER_INTERACTIVE (0x21): keep physics workers on
                        // Performance cores alongside Unity's main thread.
                        let _ = pthread_set_qos_class_self_np(0x21, 0);
                    }
                })
                .build()
                .expect("failed to build rapier thread pool"),
        )
    })
    .clone()
}
mod bodies;
mod ffi;
mod query;
mod soft;
use bodies::*;
use query::*;
use soft::*;

type V = Vector;
type Result<T = ()> = std::result::Result<T, i32>;
const INVALID: i32 = -1;
const DUPLICATE: i32 = -2;
const MISSING: i32 = -3;
const CORRUPT: i32 = -4;
const PANIC: i32 = -5;
const NUMERIC: i32 = -6;
const ABI: u32 = 0x0361_0003;
fn require(ok: bool) -> Result {
    if ok {
        Ok(())
    } else {
        Err(INVALID)
    }
}
fn finite(numbers: &[f32]) -> bool {
    numbers.iter().all(|n| n.is_finite() && n.abs() <= 1.0e12)
}
fn valid(v: V) -> bool {
    finite(&v.to_array())
}
fn positive(v: V) -> bool {
    valid(v) && v.min_element() > 0.0
}
fn groups(layer: u32, mask: u32) -> InteractionGroups {
    InteractionGroups::new(
        Group::from_bits_retain(layer),
        Group::from_bits_retain(mask),
        InteractionTestMode::And,
    )
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Settings {
    gravity: V,
    dt: f32,
    length: f32,
    iterations: u32,
    pgs: u32,
    ccd: u32,
    extra: u32,
    warmstart: f32,
    frequency: f32,
    damping: f32,
    flags: u32,
}
#[repr(C)]
#[derive(Clone, Copy, Default, Debug)]
struct Event {
    kind: u32,
    a: u32,
    b: u32,
    value: f32,
}
#[derive(Default)]
struct Events(Mutex<Vec<Event>>);
impl Events {
    fn push(&self, kind: u32, a: u32, b: u32, value: f32) {
        self.0.lock().unwrap().push(Event { kind, a, b, value });
    }
}
fn owner(c: &ColliderSet, h: ColliderHandle) -> u32 {
    c.get(h).map_or(0, |c| c.user_data as u32)
}
impl EventHandler for Events {
    fn handle_collision_event(
        &self,
        _: &RigidBodySet,
        c: &ColliderSet,
        e: CollisionEvent,
        _: Option<&ContactPair>,
    ) {
        let kind = if e.started() { 1 } else { 2 };
        self.push(
            if e.sensor() { kind + 2 } else { kind },
            owner(c, e.collider1()),
            owner(c, e.collider2()),
            0.,
        );
    }
    fn handle_contact_force_event(
        &self,
        _: f32,
        _: &RigidBodySet,
        c: &ColliderSet,
        p: &ContactPair,
        f: f32,
    ) {
        self.push(5, owner(c, p.collider1), owner(c, p.collider2), f);
    }
    fn handle_soft_body_tear_event(&self, s: &SoftBodySet, e: &SoftBodyTearEvent) {
        self.push(7, s[e.soft_body].user_data as u32, 0, e.pieces.len() as f32);
    }
}
struct Hooks;
impl PhysicsHooks for Hooks {
    fn modify_solver_contacts(&self, c: &mut ContactModificationContext) {
        let first = c.colliders[c.collider1].user_data >> 32 != 0;
        let second = c.colliders[c.collider2].user_data >> 32 != 0;
        if let Some(m) = c.rigid_mut() {
            if (first && m.manifold.local_n1.y < 0.6) || (second && m.manifold.local_n2.y < 0.6) {
                m.solver_contacts.clear();
            }
        }
    }
}

#[derive(Serialize, Deserialize)]
struct State {
    world: PhysicsWorld,
    tick: u64,
    bodies: BTreeMap<u32, RigidBodyHandle>,
    joints: BTreeMap<u32, Link>,
    soft: BTreeMap<u32, SoftBodyHandle>,
    next_piece: u32,
    controllers: BTreeMap<u32, rapier2d::control::PidController>,
}
#[derive(Default)]
struct Scratch {
    events: Events,
    broken: Vec<(u32, f32)>,
    hits: Vec<Hit>,
    lines: Lines,
    bytes: Vec<u8>,
    body_list: Vec<(u32, RigidBodyHandle)>,
    body_list_dirty: bool,
}
struct Context {
    state: State,
    scratch: Scratch,
    poisoned: bool,
}
impl State {
    fn init_runtime(&mut self) {
        self.world.physics_pipeline.counters.disable();
        self.world.set_thread_pool(Some(shared_pool()));
    }
    fn new(settings: Settings) -> Result<Self> {
        let mut s = State {
            world: PhysicsWorld::default(),
            tick: 0,
            bodies: BTreeMap::new(),
            joints: BTreeMap::new(),
            soft: BTreeMap::new(),
            next_piece: 0x80000000,
            controllers: BTreeMap::new(),
        };
        s.init_runtime();
        s.configure(settings)?;
        Ok(s)
    }
    fn configure(&mut self, d: Settings) -> Result {
        require(
            valid(d.gravity)
                && finite(&[d.dt, d.length, d.warmstart, d.frequency, d.damping])
                && (0.00001..=1.).contains(&d.dt)
                && d.length > 0.
                && (1..=256).contains(&d.iterations)
                && (1..=256).contains(&d.pgs)
                && d.ccd <= 128
                && d.extra <= 128
                && (0.0..=1.0).contains(&d.warmstart)
                && d.frequency > 0.
                && d.damping >= 0.,
        )?;
        self.world.gravity = d.gravity;
        let p = &mut self.world.integration_parameters;
        p.dt = d.dt;
        p.min_ccd_dt = d.dt / 100.;
        p.length_unit = d.length;
        p.num_solver_iterations = d.iterations as usize;
        p.num_internal_pgs_iterations = d.pgs as usize;
        p.max_ccd_substeps = d.ccd as usize;
        p.soft_bodies.max_extra_substeps = d.extra as usize;
        p.warmstart_coefficient = d.warmstart;
        p.contact_softness = SpringCoefficients::new(d.frequency, d.damping);
        p.contact_clustering = d.flags & 1 != 0;
        p.contact_recycling = d.flags & 2 != 0;
        p.warmstart_joints = d.flags & 4 != 0;
        p.friction_in_bias_pass = d.flags & 8 != 0;
        Ok(())
    }
    fn check_id(&self, id: u32) -> Result {
        require(id > 0 && id < 0x80000000)?;
        if self.bodies.contains_key(&id) || self.soft.contains_key(&id) {
            Err(DUPLICATE)
        } else {
            Ok(())
        }
    }
    fn body(&self, id: u32) -> Result<RigidBodyHandle> {
        self.bodies
            .get(&id)
            .copied()
            .or_else(|| {
                self.soft
                    .get(&id)
                    .map(|h| self.world.soft_bodies[*h].root_body())
            })
            .ok_or(MISSING)
    }
    fn step(&mut self, s: &mut Scratch, commands: &[Command]) -> Result {
        // Reject the whole frame before applying the first command.
        for c in commands {
            self.check_command(c)?;
        }
        s.events.0.get_mut().unwrap().clear();
        for c in commands {
            self.apply(c, &s.events);
        }
        self.world.step_with_events(&Hooks, &s.events);
        self.tick += 1;
        if !self.world.quarantine().is_empty() {
            return Err(NUMERIC);
        }
        if !self.soft.is_empty() {
            self.collect_pieces(&s.events);
        }
        for (&id, j) in &self.joints {
            if let Link::Impulse(h, threshold) = *j {
                if threshold > 0. {
                    if let Some(joint) = self.world.impulse_joints.get(h) {
                        let load = joint.impulses.length();
                        if load > threshold {
                            s.broken.push((id, load));
                        }
                    }
                }
            }
        }
        for (id, load) in s.broken.drain(..) {
            self.remove_joint(id)?;
            s.events.push(6, id, 0, load);
        }
        s.events.0.get_mut().unwrap().sort_unstable_by(|a, b| {
            (a.kind, a.a, a.b)
                .cmp(&(b.kind, b.a, b.b))
                .then(a.value.total_cmp(&b.value))
        });
        Ok(())
    }
}
#[cfg(test)]
mod tests;
