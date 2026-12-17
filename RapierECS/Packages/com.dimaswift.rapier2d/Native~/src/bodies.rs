use super::*;
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Body {
    pub id: u32,
    pub kind: u32,
    pub flags: u32,
    pub pos: V,
    pub angle: f32,
    pub velocity: V,
    pub spin: f32,
    pub gravity: f32,
    pub damping: f32,
    pub angular: f32,
    pub soft_ccd: f32,
    pub mass: f32,
    pub dominance: i32,
    pub extra: u32,
    pub collider: Shape,
}
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Shape {
    pub kind: u32,
    pub flags: u32,
    pub size: V,
    pub radius: f32,
    pub offset: V,
    pub angle: f32,
    pub density: f32,
    pub friction: f32,
    pub bounce: f32,
    pub skin: f32,
    pub threshold: f32,
    pub layer: u32,
    pub mask: u32,
    pub solver: u32,
    pub solver_mask: u32,
    pub combine: u32,
}
#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq)]
pub(crate) struct Motion {
    pub id: u32,
    pub flags: u32,
    pub pos: V,
    pub angle: f32,
    pub velocity: V,
    pub spin: f32,
    pub mass: f32,
}
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Command {
    pub id: u32,
    pub kind: u32,
    pub index: u32,
    pub sequence: u32,
    pub other: u32,
    pub v: V,
    pub point: V,
    pub value: f32,
}
#[repr(C)]
#[derive(Clone, Copy, Default)]
pub(crate) struct Joint {
    pub id: u32,
    pub a: u32,
    pub b: u32,
    pub kind: u32,
    pub flags: u32,
    pub locked: u32,
    pub axis: u32,
    pub left: V,
    pub right: V,
    pub direction: V,
    pub limits: V,
    pub length: f32,
    pub stiffness: f32,
    pub damping: f32,
    pub target: f32,
    pub speed: f32,
    pub max_force: f32,
    pub breaking: f32,
}
#[derive(Copy, Clone, Serialize, Deserialize)]
pub(crate) enum Link {
    Impulse(ImpulseJointHandle, f32),
    Multi(MultibodyJointHandle),
}
fn body_type(k: u32) -> Result<RigidBodyType> {
    Ok(match k {
        0 => RigidBodyType::Dynamic,
        1 => RigidBodyType::Fixed,
        2 => RigidBodyType::KinematicPositionBased,
        3 => RigidBodyType::KinematicVelocityBased,
        _ => return Err(INVALID),
    })
}
fn rule(k: u32) -> CoefficientCombineRule {
    match k & 3 {
        1 => CoefficientCombineRule::Min,
        2 => CoefficientCombineRule::Multiply,
        3 => CoefficientCombineRule::Max,
        _ => CoefficientCombineRule::Average,
    }
}
impl Shape {
    pub fn shape(&self, p: &[V]) -> Result<SharedShape> {
        let r = self.radius;
        let v = self.size;
        require(valid(v) && finite(&[r]) && r >= 0. && p.iter().all(|&x| valid(x)))?;
        Ok(match self.kind {
            1 if r > 0. => SharedShape::ball(r),
            2 if positive(v) => {
                if r > 0. {
                    SharedShape::round_cuboid(v.x, v.y, r)
                } else {
                    SharedShape::cuboid(v.x, v.y)
                }
            }
            3 if r > 0. && v.x >= 0. => SharedShape::capsule_y(v.x, r),
            4 if r > 0. && v.x >= 0. => SharedShape::capsule_x(v.x, r),
            5 if v.length_squared() > 1e-10 => SharedShape::segment(-v, v),
            6 if v.length_squared() > 1e-10 => SharedShape::halfspace(v.normalize()),
            7 if p.len() == 3 && (p[1] - p[0]).perp_dot(p[2] - p[0]).abs() > 1e-10 => {
                if r > 0. {
                    SharedShape::round_triangle(p[0], p[1], p[2], r)
                } else {
                    SharedShape::triangle(p[0], p[1], p[2])
                }
            }
            8 if p.len() >= 3 => if r > 0. {
                SharedShape::round_convex_hull(p, r)
            } else {
                SharedShape::convex_hull(p)
            }
            .ok_or(INVALID)?,
            9 if p.len() >= 2 => SharedShape::polyline(p.to_vec(), None),
            10 if p.len() >= 2 && positive(v) => {
                SharedShape::heightfield(p.iter().map(|x| x.y).collect(), v)
            }
            11 if p.len() >= 3 && p.len() % 3 == 0 => SharedShape::trimesh(
                p.to_vec(),
                (0..p.len() as u32)
                    .step_by(3)
                    .map(|i| [i, i + 1, i + 2])
                    .collect(),
            )
            .map_err(|_| INVALID)?,
            12 if !p.is_empty() && positive(v) => SharedShape::voxels_from_points(v, p),
            13 if p.len() >= 3 && p.len() <= 4096 => {
                let indices: Vec<_> = (0..p.len() as u32)
                    .map(|i| [i, (i + 1) % p.len() as u32])
                    .collect();
                if r > 0. {
                    SharedShape::round_convex_decomposition(p, &indices, r)
                } else {
                    SharedShape::convex_decomposition(p, &indices)
                }
            }
            14 if p.len() >= 2 && r > 0. => SharedShape::compound(
                p.iter()
                    .map(|&v| (Pose::from_translation(v), SharedShape::ball(r)))
                    .collect(),
            ),
            _ => return Err(INVALID),
        })
    }
    pub fn build(&self, id: u32, p: &[V]) -> Result<ColliderBuilder> {
        require(
            valid(self.offset)
                && finite(&[
                    self.angle,
                    self.density,
                    self.friction,
                    self.bounce,
                    self.skin,
                    self.threshold,
                ])
                && self.density >= 0.
                && self.friction >= 0.
                && self.bounce >= 0.
                && self.skin >= 0.
                && self.threshold >= 0.,
        )?;
        let mut events = ActiveEvents::empty();
        if self.flags & 2 != 0 {
            events |= ActiveEvents::COLLISION_EVENTS;
        }
        if self.flags & 4 != 0 {
            events |= ActiveEvents::CONTACT_FORCE_EVENTS;
        }
        let mut c = ColliderBuilder::new(self.shape(p)?)
            .translation(self.offset)
            .rotation(self.angle)
            .user_data(id as u128)
            .density(self.density)
            .friction(self.friction)
            .restitution(self.bounce)
            .friction_combine_rule(rule(self.combine))
            .restitution_combine_rule(rule(self.combine >> 2))
            .contact_skin(self.skin)
            .sensor(self.flags & 1 != 0)
            .active_events(events)
            .collision_groups(groups(self.layer, self.mask))
            .solver_groups(groups(self.solver, self.solver_mask))
            .contact_force_event_threshold(self.threshold);
        if self.flags & 8 != 0 {
            c = c.active_collision_types(ActiveCollisionTypes::all());
        }
        if self.flags & 16 != 0 {
            c = c
                .active_hooks(ActiveHooks::MODIFY_SOLVER_CONTACTS)
                .user_data((1u128 << 32) | id as u128);
        }
        if self.flags & 32 != 0 {
            c = c.mass(self.density);
        }
        Ok(c)
    }
}
impl Body {
    fn validate(&self) -> Result {
        body_type(self.kind)?;
        require(
            valid(self.pos)
                && valid(self.velocity)
                && finite(&[
                    self.angle,
                    self.spin,
                    self.gravity,
                    self.damping,
                    self.angular,
                    self.soft_ccd,
                    self.mass,
                ])
                && self.damping >= 0.
                && self.angular >= 0.
                && self.mass >= 0.
                && self.soft_ccd >= 0.
                && (-127..=127).contains(&self.dominance)
                && self.extra <= 256,
        )
    }
}
impl State {
    pub fn spawn(&mut self, ds: &[Body]) -> Result {
        let mut prev = 0;
        // Batch is sorted by stable ID by the caller. Validate before mutating.
        for d in ds {
            self.check_id(d.id)?;
            if d.id == prev {
                return Err(DUPLICATE);
            }
            require(d.id > prev && d.collider.kind <= 6)?;
            d.validate()?;
            if d.collider.kind != 0 {
                let _ = d.collider.build(d.id, &[])?;
            }
            prev = d.id;
        }
        for d in ds {
            let f = d.flags;
            let b = RigidBodyBuilder::new(body_type(d.kind)?)
                .translation(d.pos)
                .rotation(d.angle)
                .linvel(d.velocity)
                .angvel(d.spin)
                .gravity_scale(d.gravity)
                .linear_damping(d.damping)
                .angular_damping(d.angular)
                .ccd_enabled(f & 1 != 0)
                .can_sleep(f & 2 == 0)
                .sleeping(f & 4 != 0)
                .enabled_translations(f & 8 == 0, f & 16 == 0)
                .enabled(f & 64 == 0)
                .allow_fast_rotation(f & 128 != 0)
                .additional_mass(d.mass)
                .dominance_group(d.dominance as i8)
                .additional_solver_iterations(d.extra as usize)
                .soft_ccd_prediction(d.soft_ccd)
                .user_data(d.id as u128);
            let h = self
                .world
                .insert_body(if f & 32 != 0 { b.lock_rotations() } else { b });
            self.bodies.insert(d.id, h);
            if d.collider.kind != 0 {
                self.world
                    .insert_collider(d.collider.build(d.id, &[])?, Some(h));
            }
        }
        Ok(())
    }
    pub fn remove(&mut self, id: u32) -> Result {
        if let Some(h) = self.bodies.remove(&id) {
            self.world.remove_body(h);
            self.controllers.remove(&id);
        } else if let Some(h) = self.soft.remove(&id) {
            self.world.remove_soft_body(h);
        } else {
            return Err(MISSING);
        }
        self.joints.retain(|_, j| match j {
            Link::Impulse(h, _) => self.world.impulse_joints.get(*h).is_some(),
            Link::Multi(h) => self.world.multibody_joints.get(*h).is_some(),
        });
        Ok(())
    }
    #[inline]
    pub fn motion_handle(&self, id: u32, handle: RigidBodyHandle) -> Motion {
        let b = &self.world.bodies[handle];
        Motion {
            id,
            flags: (b.is_sleeping() as u32)
                | ((b.is_enabled() as u32) << 1)
                | ((b.is_ccd_active() as u32) << 2),
            pos: b.translation(),
            angle: b.rotation().angle(),
            velocity: b.linvel(),
            spin: b.angvel(),
            mass: b.mass(),
        }
    }
    pub fn motion(&self, id: u32) -> Result<Motion> {
        Ok(self.motion_handle(id, self.body(id)?))
    }
    pub fn joint(&mut self, d: &Joint) -> Result {
        require(
            d.id != 0
                && d.a != d.b
                && valid(d.left)
                && valid(d.right)
                && valid(d.direction)
                && valid(d.limits)
                && finite(&[
                    d.length,
                    d.stiffness,
                    d.damping,
                    d.target,
                    d.speed,
                    d.max_force,
                    d.breaking,
                ])
                && d.length >= 0.
                && d.stiffness >= 0.
                && d.damping >= 0.
                && d.max_force >= 0.
                && d.breaking >= 0.
                && d.axis <= 2
                && d.locked <= 7,
        )?;
        if self.joints.contains_key(&d.id) {
            return Err(DUPLICATE);
        }
        let a = self.body(d.a)?;
        let b = self.body(d.b)?;
        let mut j: GenericJoint = match d.kind {
            0 => FixedJoint::new().into(),
            1 => RevoluteJoint::new().into(),
            2 if d.direction.length_squared() > 1e-10 => {
                PrismaticJoint::new(d.direction.normalize()).into()
            }
            3 => RopeJoint::new(d.length).into(),
            4 => SpringJoint::new(d.length, d.stiffness, d.damping).into(),
            5 => GenericJoint::new(JointAxesMask::from_bits_retain(d.locked as u8)),
            _ => return Err(INVALID),
        };
        j.set_local_anchor1(d.left)
            .set_local_anchor2(d.right)
            .set_contacts_enabled(d.flags & 1 != 0);
        let axis = [JointAxis::LinX, JointAxis::LinY, JointAxis::AngX][d.axis as usize];
        if d.flags & 2 != 0 {
            require(d.limits.x <= d.limits.y)?;
            j.set_limits(axis, d.limits.to_array());
        }
        if d.flags & 4 != 0 {
            j.set_motor(axis, d.target, d.speed, d.stiffness, d.damping)
                .set_motor_max_force(axis, d.max_force);
        }
        if d.flags & 16 != 0 {
            j.set_motor_model(axis, MotorModel::ForceBased);
        }
        let link = if d.flags & 8 != 0 {
            require(d.breaking == 0.)?;
            Link::Multi(self.world.insert_multibody_joint(a, b, j).ok_or(INVALID)?)
        } else {
            Link::Impulse(self.world.insert_impulse_joint(a, b, j), d.breaking)
        };
        self.joints.insert(d.id, link);
        Ok(())
    }
    pub fn remove_joint(&mut self, id: u32) -> Result {
        match self.joints.remove(&id).ok_or(MISSING)? {
            Link::Impulse(h, _) => {
                self.world.remove_impulse_joint(h);
            }
            Link::Multi(h) => self.world.remove_multibody_joint(h),
        }
        Ok(())
    }
    pub fn check_command(&self, c: &Command) -> Result {
        require(valid(c.v) && valid(c.point) && finite(&[c.value]))?;
        match c.kind {
            0..=17 => {
                let h = *self.bodies.get(&c.id).ok_or(MISSING)?;
                if c.kind == 8 {
                    require(
                        self.world.bodies[h].body_type() == RigidBodyType::KinematicPositionBased,
                    )?;
                }
                if c.kind == 13 {
                    require(c.v.min_element() >= 0.)?;
                }
                if c.kind == 14 {
                    body_type(c.index)?;
                }
                if c.kind >= 15 {
                    require((c.index as usize) < self.world.bodies[h].colliders().len())?;
                }
                if c.kind == 16 {
                    require(c.v.min_element() >= 0.)?;
                }
            }
            18 => {
                require(c.index <= 2 && c.point.min_element() >= 0. && c.value >= 0.)?;
                if !matches!(self.joints.get(&c.id), Some(Link::Impulse(..))) {
                    return Err(MISSING);
                }
            }
            19..=31 => self.check_soft(c)?,
            32..=38 => {
                let h = *self.bodies.get(&c.id).ok_or(MISSING)?;
                match c.kind {
                    32 => require(c.v.x >= 0.)?,
                    33 => require(c.index <= 7)?,
                    34 => require(c.value >= 0.)?,
                    35 => require((-127.0..=127.0).contains(&c.value))?,
                    _ => {
                        require((c.index as usize) < self.world.bodies[h].colliders().len())?;
                        if c.kind == 37 {
                            require(c.value >= 0.)?;
                        }
                    }
                }
            }
            44 => {
                if !self.controllers.contains_key(&c.id) {
                    return Err(MISSING);
                }
            }
            39..=43 => {
                self.soft_ref(c.id)?;
                if c.kind == 39 {
                    require(c.value > 0.)?;
                }
                if c.kind == 40 {
                    require(c.v.x > 0.)?;
                }
            }
            _ => return Err(INVALID),
        }
        Ok(())
    }
    pub fn apply(&mut self, c: &Command, events: &Events) {
        if c.kind == 44 {
            let b = &mut self.world.bodies[self.bodies[&c.id]];
            let pid = self.controllers.get_mut(&c.id).unwrap();
            let delta = pid.rigid_body_correction(
                self.world.integration_parameters.dt,
                b,
                Pose::new(c.v, c.value),
                RigidBodyVelocity::new(c.point, 0.0),
            );
            b.set_vels(*b.vels() + delta, true);
            return;
        }
        if c.kind >= 39 {
            let b = &mut self.world.soft_bodies[self.soft[&c.id]];
            match c.kind {
                39 => b.apply_impulse_at_point(c.v, c.point, c.value, true),
                40 => b.apply_radial_impulse(c.point, c.value, c.v.x, true),
                41 => b.set_enabled(c.value > 0.),
                42 => b.set_solver(if c.value > 0. {
                    SoftBodySolver::Fem
                } else {
                    SoftBodySolver::Constraints
                }),
                _ => b.enable_volume_preservation(c.value > 0.),
            }
            return;
        }
        if (19..=31).contains(&c.kind) {
            self.apply_soft(c, events);
            return;
        }
        if c.kind == 18 {
            if let Link::Impulse(h, _) = self.joints[&c.id] {
                let j = self.world.impulse_joints.get_mut(h, true).unwrap();
                let axis = [JointAxis::LinX, JointAxis::LinY, JointAxis::AngX][c.index as usize];
                j.data
                    .set_motor(axis, c.v.x, c.v.y, c.point.x, c.point.y)
                    .set_motor_max_force(axis, c.value);
            }
            return;
        }
        let b = &mut self.world.bodies[self.bodies[&c.id]];
        match c.kind {
            0 => b.apply_impulse(c.v, true),
            1 => b.apply_impulse_at_point(c.v, c.point, true),
            2 => b.apply_torque_impulse(c.value, true),
            3 => b.add_force(c.v, true),
            4 => b.add_force_at_point(c.v, c.point, true),
            5 => b.add_torque(c.value, true),
            6 => {
                b.reset_forces(true);
                b.reset_torques(true);
            }
            7 => b.set_position(Pose::new(c.v, c.value), true),
            8 => b.set_next_kinematic_position(Pose::new(c.v, c.value)),
            9 => {
                b.set_linvel(c.v, true);
                b.set_angvel(c.value, true);
            }
            10 => {
                if c.value > 0. {
                    b.wake_up(true)
                } else {
                    b.sleep()
                }
            }
            11 => b.set_enabled(c.value > 0.),
            12 => b.set_gravity_scale(c.value, true),
            13 => {
                b.set_linear_damping(c.v.x);
                b.set_angular_damping(c.v.y);
            }
            14 => b.set_body_type(body_type(c.index).unwrap(), true),
            32 => {
                b.enable_ccd(c.value > 0.);
                b.set_soft_ccd_prediction(c.v.x);
            }
            33 => {
                b.set_enabled_translations(c.index & 1 == 0, c.index & 2 == 0, true);
                b.lock_rotations(c.index & 4 != 0, true);
            }
            34 => b.set_additional_mass(c.value, true),
            35 => b.set_dominance_group(c.value as i8),
            _ => {
                let coll = &mut self.world.colliders[b.colliders()[c.index as usize]];
                match c.kind {
                    15 => coll.set_sensor(c.value > 0.),
                    16 => {
                        coll.set_friction(c.v.x);
                        coll.set_restitution(c.v.y);
                    }
                    17 => coll.set_enabled(c.value > 0.),
                    36 => {
                        coll.set_translation_wrt_parent(c.v);
                        coll.set_rotation_wrt_parent(c.value);
                    }
                    37 => coll.set_density(c.value),
                    _ => coll.set_contact_skin(c.value.max(0.)),
                }
            }
        }
    }
}
