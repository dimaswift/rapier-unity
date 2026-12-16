use super::*;
use rapier2d::{
    control::{CharacterAutostep, CharacterLength, KinematicCharacterController},
    parry::{
        bounding_volume::Aabb,
        query::{NonlinearRigidMotion, ShapeCastOptions},
    },
};
#[repr(C)]
#[derive(Default, Copy, Clone)]
pub(crate) struct Query {
    pub kind: u32,
    pub flags: u32,
    pub exclude: u32,
    pub layer: u32,
    pub mask: u32,
    pub origin: V,
    pub direction: V,
    pub distance: f32,
    pub angle: f32,
    pub spin: f32,
    pub shape: bodies::Shape,
    pub step: f32,
    pub snap: f32,
    pub slope: f32,
}
#[repr(C)]
#[derive(Default, Copy, Clone, Debug)]
pub(crate) struct Hit {
    pub id: u32,
    pub other: u32,
    pub point: V,
    pub normal: V,
    pub distance: f32,
    pub flags: u32,
}
#[repr(C)]
#[derive(Default, Clone, Copy)]
pub(crate) struct Line {
    pub a: V,
    pub b: V,
    pub color: [f32; 4],
}
#[derive(Default)]
pub(crate) struct Lines(pub Vec<Line>);
impl DebugRenderBackend for Lines {
    fn draw_line(&mut self, _: DebugRenderObject, a: V, b: V, color: [f32; 4]) {
        self.0.push(Line { a, b, color })
    }
}
impl State {
    pub fn query(&self, d: &Query, out: &mut Vec<Hit>) -> Result {
        out.clear();
        let w = &self.world;
        let o = d.origin;
        let dir = d.direction;
        let max = d.distance;
        require(
            valid(o)
                && valid(dir)
                && finite(&[max, d.angle, d.spin, d.step, d.snap, d.slope])
                && max >= 0.,
        )?;
        let solid = d.flags & 32 == 0;
        let f = QueryFilter {
            flags: QueryFilterFlags::from_bits_truncate(d.flags & 31),
            groups: Some(groups(d.layer, d.mask)),
            exclude_rigid_body: if d.exclude == 0 {
                None
            } else {
                Some(self.body(d.exclude)?)
            },
            ..Default::default()
        };
        let id = |h| owner(&w.colliders, h);
        let hit = |h| Hit {
            id: id(h),
            ..Hit::default()
        };
        match d.kind {
            0 | 1 => {
                require(dir.length_squared() > 1.0e-12)?;
                let ray = Ray::new(o, dir.normalize());
                let mut push = |h, x: RayIntersection| {
                    out.push(Hit {
                        point: ray.point_at(x.time_of_impact),
                        normal: x.normal,
                        distance: x.time_of_impact,
                        ..hit(h)
                    })
                };
                if d.kind == 0 {
                    if let Some((h, x)) = w.cast_ray_and_get_normal(&ray, max, solid, f) {
                        push(h, x);
                    }
                } else {
                    for (h, _, x) in w.intersect_ray(ray, max, solid, f) {
                        push(h, x);
                    }
                }
            }
            2 => {
                if let Some((h, x)) = w.project_point(o, max, solid, f) {
                    out.push(Hit {
                        point: x.point,
                        distance: x.point.distance(o),
                        flags: x.is_inside as u32,
                        ..hit(h)
                    });
                }
            }
            3 => {
                for (h, _) in w.intersect_point(o, f) {
                    out.push(hit(h));
                }
            }
            4 => {
                require(positive(dir))?;
                for (h, _) in w.intersect_aabb_conservative(Aabb::new(o - dir, o + dir), f) {
                    out.push(hit(h));
                }
            }
            5..=8 => {
                let shape = d.shape.shape(&[])?;
                let pose = Pose::new(o, d.angle);
                if d.kind == 5 {
                    for (h, _) in w.intersect_shape(pose, shape.as_ref(), f) {
                        out.push(hit(h));
                    }
                } else if d.kind == 8 {
                    let mut k = KinematicCharacterController::default();
                    if d.step > 0. {
                        k.autostep = Some(CharacterAutostep {
                            max_height: CharacterLength::Absolute(d.step),
                            min_width: CharacterLength::Relative(0.5),
                            include_dynamic_bodies: false,
                        });
                    }
                    if d.snap > 0. {
                        k.snap_to_ground = Some(CharacterLength::Absolute(d.snap));
                    }
                    if d.slope > 0. {
                        k.max_slope_climb_angle = d.slope;
                    }
                    k.slide = d.flags & 64 == 0;
                    let movement = k.move_shape(
                        w.integration_parameters.dt,
                        &w.query_pipeline_with_filter(f),
                        shape.as_ref(),
                        &pose,
                        dir,
                        |c| {
                            out.push(Hit {
                                point: c.hit.witness1,
                                normal: c.hit.normal1,
                                ..hit(c.handle)
                            })
                        },
                    );
                    out.insert(
                        0,
                        Hit {
                            point: movement.translation,
                            flags: movement.grounded as u32
                                | ((movement.is_sliding_down_slope as u32) << 1),
                            ..Default::default()
                        },
                    );
                    return Ok(());
                } else {
                    let cast = if d.kind == 6 {
                        w.cast_shape(
                            &pose,
                            dir,
                            shape.as_ref(),
                            ShapeCastOptions {
                                max_time_of_impact: max,
                                stop_at_penetration: solid,
                                ..Default::default()
                            },
                            f,
                        )
                    } else {
                        w.cast_shape_nonlinear(
                            &NonlinearRigidMotion::new(pose, V::ZERO, dir, d.spin),
                            shape.as_ref(),
                            0.,
                            max,
                            solid,
                            f,
                        )
                    };
                    if let Some((h, x)) = cast {
                        out.push(Hit {
                            point: x.witness1,
                            normal: x.normal1,
                            distance: x.time_of_impact,
                            ..hit(h)
                        });
                    }
                }
            }
            9 => {
                for p in w.contact_pairs() {
                    if p.has_any_active_contact()
                        && f.test(&w.bodies, p.collider1, &w.colliders[p.collider1])
                        && f.test(&w.bodies, p.collider2, &w.colliders[p.collider2])
                    {
                        let mut h = Hit {
                            other: id(p.collider2),
                            distance: p.total_impulse_magnitude(),
                            ..hit(p.collider1)
                        };
                        if let Some((m, c)) = p.find_deepest_contact() {
                            h.normal = m.data.normal;
                            h.point = *w.colliders[p.collider1].position() * c.local_p1;
                        }
                        out.push(h);
                    }
                }
            }
            10 => {
                for (a, _, b, _, touch) in w.intersection_pairs() {
                    if touch
                        && f.test(&w.bodies, a, &w.colliders[a])
                        && f.test(&w.bodies, b, &w.colliders[b])
                    {
                        out.push(Hit {
                            other: id(b),
                            ..hit(a)
                        });
                    }
                }
            }
            _ => return Err(INVALID),
        }
        out.sort_unstable_by(|a, b| {
            a.distance
                .total_cmp(&b.distance)
                .then((a.id, a.other).cmp(&(b.id, b.other)))
        });
        Ok(())
    }
}
