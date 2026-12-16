use super::*;
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Soft {
    pub id: u32,
    pub kind: u32,
    pub flags: u32,
    pub nx: u32,
    pub ny: u32,
    pub center: V,
    pub size: V,
    pub mass: f32,
    pub radius: f32,
    pub stiffness: f32,
    pub damping: f32,
    pub gravity: f32,
    pub drag: f32,
    pub tear_strain: f32,
    pub tear_force: f32,
    pub plastic_yield: f32,
    pub creep: f32,
    pub plastic_max: f32,
    pub pressure: f32,
    pub young: f32,
    pub poisson: f32,
    pub layer: u32,
    pub mask: u32,
}
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Particle {
    pub pos: V,
    pub velocity: V,
}
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct SoftInfo {
    pub id: u32,
    pub version: u32,
    pub count: u32,
    pub edges: u32,
    pub cells: u32,
    pub boundary: u32,
    pub center: V,
    pub mass: f32,
    pub volume: f32,
}
impl State {
    pub fn add_soft(&mut self, d: &Soft, p: &[V]) -> Result {
        self.add_soft_mesh(d, p, &[])
    }
    pub fn add_soft_mesh(&mut self, d: &Soft, p: &[V], cells: &[[u32; 3]]) -> Result {
        self.check_id(d.id)?;
        let n = d.nx as usize;
        let m = d.ny as usize;
        require(
            valid(d.center)
                && valid(d.size)
                && p.iter().all(|&x| valid(x))
                && p.len() <= 65536
                && finite(&[
                    d.mass,
                    d.radius,
                    d.stiffness,
                    d.damping,
                    d.gravity,
                    d.drag,
                    d.tear_strain,
                    d.tear_force,
                    d.plastic_yield,
                    d.creep,
                    d.plastic_max,
                    d.pressure,
                    d.young,
                    d.poisson,
                ])
                && d.mass > 0.
                && d.radius > 0.
                && d.stiffness > 0.
                && d.damping >= 0.
                && d.drag >= 0.
                && d.pressure > 0.
                && d.young > 0.
                && (-0.99..0.5).contains(&d.poisson)
                && d.tear_strain >= 0.
                && d.tear_force >= 0.
                && d.plastic_yield >= 0.
                && d.creep >= 0.
                && d.plastic_max >= 0.
                && n <= 65536
                && m <= 65536,
        )?;
        let mut b = match d.kind {
            0 if n >= 2 && m >= 2 && n * m <= 65536 && positive(d.size) => {
                SoftBodyBuilder::grid(d.center, d.size, n, m)
            }
            1 if n >= 3 && d.size.x > 0. => {
                // Seed the ring using Rapier's libm-backed trait even on different targets.
                use rapier2d::na::ComplexField;
                let points = (0..n)
                    .map(|i| {
                        let a = i as f32 / n as f32 * std::f32::consts::TAU;
                        d.center + V::new(ComplexField::cos(a), ComplexField::sin(a)) * d.size.x
                    })
                    .collect();
                SoftBodyBuilder::polygon(points)
            }
            2 if n >= 2 && d.center != d.size => SoftBodyBuilder::rope(d.center, d.size, n),
            3 if p.len() >= 3 => SoftBodyBuilder::polygon(p.to_vec()),
            4 if p.len() >= 2 => SoftBodyBuilder::polyline(p.to_vec(), None).ok_or(INVALID)?,
            5 | 6 if p.len() >= 3 && !cells.is_empty() && cells.len() <= 131072 => {
                for &[a, b, c] in cells {
                    require((a.max(b).max(c) as usize) < p.len())?;
                    let area =
                        (p[b as usize] - p[a as usize]).perp_dot(p[c as usize] - p[a as usize]);
                    require(area > 1.0e-9)?;
                }
                if d.kind == 5 {
                    SoftBodyBuilder::new(p.to_vec()).cells(cells.to_vec())
                } else {
                    SoftBodyBuilder::trimesh(p.to_vec(), cells.to_vec()).ok_or(INVALID)?
                }
            }
            _ => return Err(INVALID),
        };
        let mut material =
            SoftBodyMaterial::uniform(SpringCoefficients::new(d.stiffness, d.damping));
        material.young_modulus = d.young;
        material.poisson_ratio = d.poisson;
        if d.tear_force > 0. {
            material.tear_force = Some(d.tear_force);
        }
        if d.tear_strain > 0. {
            material.tear_strain = Some(d.tear_strain);
        }
        if d.creep > 0. {
            material.plastic_yield = d.plastic_yield;
            material.plastic_creep = d.creep;
            material.plastic_max = d.plastic_max;
            material.edge_plastic_yield = d.plastic_yield;
            material.edge_plastic_creep = d.creep;
            material.edge_plastic_max = d.plastic_max;
        }
        let f = d.flags;
        if f & 1 != 0 {
            b = b.solver(SoftBodySolver::Fem);
        }
        if f & 32 != 0 {
            b = b.tension_only();
        }
        let count = b.particle_positions().len() as u32;
        let pins = [
            (f & 64 != 0).then_some(0),
            (f & 128 != 0).then_some(count - 1),
        ];
        b = b
            .pinned_particles(pins.into_iter().flatten())
            .user_data(d.id as u128)
            .mass(d.mass)
            .particle_radius(d.radius)
            .material(material)
            .linear_damping(d.drag)
            .gravity_scale(d.gravity)
            .self_contacts(f & 2 != 0)
            .shape_matching(f & 4 != 0)
            .can_sleep(f & 8 == 0)
            .volume_preservation(f & 16 != 0)
            .volume_factor(d.pressure)
            .surface_collider(
                ColliderBuilder::ball(d.radius)
                    .user_data(d.id as u128)
                    .collision_groups(groups(d.layer, d.mask))
                    .active_events(ActiveEvents::COLLISION_EVENTS),
            );
        let h = self.world.insert_soft_body(b);
        self.soft.insert(d.id, h);
        Ok(())
    }
    pub fn soft_ref(&self, id: u32) -> Result<&SoftBody> {
        Ok(&self.world.soft_bodies[*self.soft.get(&id).ok_or(MISSING)?])
    }
    pub fn collect_pieces(&mut self, events: &Events) {
        // Rapier duplicates user data on splits. Assign deterministic child IDs
        // in arena order, also rebinding collision event ownership.
        for (h, b) in self.world.soft_bodies.iter_mut() {
            let old = b.user_data as u32;
            if self.soft.get(&old) == Some(&h) {
                continue;
            }
            let id = self.next_piece;
            self.next_piece = self.next_piece.checked_add(1).expect("piece id overflow");
            b.user_data = id as u128;
            for mesh in b.meshes() {
                self.world.colliders[mesh.collider()].user_data = id as u128;
            }
            self.soft.insert(id, h);
            events.push(8, old, id, 0.);
        }
        self.soft
            .retain(|_, h| self.world.soft_bodies.get(*h).is_some());
    }
    pub fn cut(&mut self, c: &Command, events: &Events) -> Result {
        let h = *self.soft.get(&c.id).ok_or(MISSING)?;
        let b = &self.world.soft_bodies[h];
        let event = match c.kind {
            0 if valid(c.v) && valid(c.point) && c.v != c.point => {
                self.world.cut_soft_body(h, &[c.v, c.point])
            }
            1 if (c.index as usize) < b.edges().len() => {
                self.world.tear_soft_body(h, &[c.index], &[])
            }
            2 if (c.index as usize) < b.cells().len() => {
                self.world.tear_soft_body(h, &[], &[c.index])
            }
            _ => return Err(INVALID),
        };
        if let Some(e) = event {
            events.push(7, c.id, 0, e.pieces.len() as f32);
            self.collect_pieces(events);
        }
        Ok(())
    }
    pub fn check_soft(&self, c: &Command) -> Result {
        let b = self.soft_ref(c.id)?;
        if (21..=25).contains(&c.kind) || c.kind >= 29 {
            require((c.index as usize) < b.num_particles())?;
        }
        if c.kind == 26 {
            require(c.value > 0.)?;
        }
        if c.kind == 30 {
            require(self.bodies.contains_key(&c.other))?;
        }
        Ok(())
    }
    pub fn apply_soft(&mut self, c: &Command, _: &Events) {
        let b = &mut self.world.soft_bodies[self.soft[&c.id]];
        let i = c.index as usize;
        match c.kind {
            19 => b.apply_impulse(c.v, true),
            20 => b.add_force(c.v, true),
            21 => b.apply_particle_impulse(i, c.v, true),
            22 => b.add_particle_force(i, c.v, true),
            23 => b.set_particle_pinned(i, c.value != 0.),
            24 => b.set_particle_position(i, c.v),
            25 => b.set_particle_velocity(i, c.v),
            26 => b.set_volume_factor(c.value),
            27 => b.reset_plasticity(),
            28 => b.reset_forces(true),
            29 => b.set_particle_kinematic_target(i, c.v),
            30 => b.attach_particle(i, self.bodies[&c.other], &self.world.bodies),
            _ => {
                b.detach_particle(i);
            }
        }
    }
}
