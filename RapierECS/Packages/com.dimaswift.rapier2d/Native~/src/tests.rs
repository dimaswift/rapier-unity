use super::*;
use bodies::Shape;
fn context() -> Context {
    let settings = Settings {
        gravity: V::new(0., -9.81),
        dt: 1. / 60.,
        length: 1.,
        iterations: 6,
        pgs: 1,
        ccd: 2,
        extra: 1,
        warmstart: 1.,
        frequency: 30.,
        damping: 5.,
        flags: 0,
    };
    Context {
        state: State::new(settings).unwrap(),
        scratch: Default::default(),
        poisoned: false,
    }
}
fn ball(id: u32, x: f32, y: f32) -> Body {
    Body {
        id,
        gravity: 1.,
        pos: V::new(x, y),
        collider: Shape {
            kind: 1,
            flags: 6,
            radius: 0.25,
            density: 1.,
            friction: 0.4,
            layer: 1,
            mask: 1,
            solver: 1,
            solver_mask: 1,
            ..Default::default()
        },
        ..Default::default()
    }
}
fn floor() -> Body {
    let mut b = ball(1, 0., 0.);
    b.kind = 1;
    b.collider.kind = 2;
    b.collider.radius = 0.;
    b.collider.size = V::new(50., 0.1);
    b
}
fn soft(id: u32) -> Soft {
    Soft {
        id,
        kind: 0,
        nx: 6,
        ny: 5,
        center: V::new(1.5, 2.),
        size: V::splat(0.7),
        mass: 1.,
        radius: 0.06,
        stiffness: 15.,
        damping: 1.,
        gravity: 1.,
        pressure: 1.,
        young: 500.,
        poisson: 0.3,
        layer: 1,
        mask: 1,
        ..Default::default()
    }
}
fn advance(c: &mut Context, n: u32) {
    for _ in 0..n {
        c.state.step(&mut c.scratch, &[]).unwrap();
    }
}
#[test]
fn rejected_inputs_are_atomic() {
    let mut c = context();
    assert_eq!(c.state.spawn(&[floor(), ball(1, 0., 0.)]), Err(DUPLICATE));
    assert!(c.state.bodies.is_empty());
    c.state.spawn(&[ball(2, 0., 1.)]).unwrap();
    let cmd = Command {
        id: 2,
        v: V::Y,
        ..Default::default()
    };
    assert_eq!(
        c.state
            .step(&mut c.scratch, &[cmd, Command { id: 8, ..cmd }]),
        Err(MISSING)
    );
    assert_eq!(c.state.motion(2).unwrap().velocity, V::ZERO);
    assert_eq!(c.state.tick, 0);
    assert_eq!(c.state.spawn(&[ball(9, f32::NAN, 0.)]), Err(INVALID));
    c.state.remove(2).unwrap();
    assert_eq!(c.state.motion(2), Err(MISSING));
}
#[test]
fn replay_with_contacts() {
    for mode in 0..3 {
        let mut c = context();
        c.state
            .spawn(&[floor(), ball(2, 0., 1.), ball(3, 0., 2.)])
            .unwrap();
        if mode > 0 {
            let mut b = soft(4);
            b.flags = mode - 1;
            c.state.add_soft(&b, &[]).unwrap();
        }
        advance(&mut c, 65);
        c.save().unwrap();
        let checkpoint = c.scratch.bytes.clone();
        let mut bad = checkpoint.clone();
        bad[30] ^= 1;
        assert_eq!(c.restore(&bad), Err(CORRUPT));
        advance(&mut c, 80);
        c.save().unwrap();
        let expected = c.scratch.bytes.clone();
        c.restore(&checkpoint).unwrap();
        advance(&mut c, 80);
        c.save().unwrap();
        assert_eq!(
            blake3::hash(&expected),
            blake3::hash(&c.scratch.bytes),
            "solver {mode}"
        );
    }
}
#[test]
fn cut_creates_addressable_pieces() {
    let mut c = context();
    c.state.add_soft(&soft(1), &[]).unwrap();
    c.state
        .cut(
            &Command {
                id: 1,
                v: V::new(1.5, 0.),
                point: V::new(1.5, 4.),
                ..Default::default()
            },
            &c.scratch.events,
        )
        .unwrap();
    assert_eq!(c.state.soft.len(), 2);
    advance(&mut c, 20);
    assert!(c.state.soft_ref(0x80000000).unwrap().num_particles() > 0);
}
#[test]
fn joint_breaks_and_events_arrive() {
    let mut c = context();
    c.state.spawn(&[floor(), ball(2, 0., 2.)]).unwrap();
    c.state
        .joint(&Joint {
            id: 10,
            a: 1,
            b: 2,
            breaking: 0.0001,
            left: V::new(0., 2.),
            ..Default::default()
        })
        .unwrap();
    let mut events = vec![];
    for _ in 0..90 {
        advance(&mut c, 1);
        events.extend(c.scratch.events.0.get_mut().unwrap().iter().map(|x| x.kind));
    }
    assert!(
        events.contains(&6) && events.contains(&1) && events.contains(&5),
        "{:?}",
        events
    );
    assert!(c.state.joints.is_empty());
    let mut hits = vec![];
    c.state
        .query(
            &Query {
                origin: V::Y * 4.,
                direction: -V::Y,
                distance: 10.,
                mask: 1,
                layer: 1,
                ..Default::default()
            },
            &mut hits,
        )
        .unwrap();
    assert_eq!(hits[0].id, 2);
}
#[test]
#[ignore = "run with cargo test --release -- --ignored --nocapture"]
fn benchmark() {
    let mut c = context();
    let mut bodies = vec![floor()];
    for i in 0..1000 {
        let mut b = ball(
            i + 2,
            (i % 50) as f32 * 0.52 - 13.,
            (i / 50) as f32 * 0.52 + 0.5,
        );
        b.flags = 2;
        b.collider.flags = 0;
        bodies.push(b);
    }
    c.state.spawn(&bodies).unwrap();
    advance(&mut c, 120);
    let mut times = vec![];
    for _ in 0..300 {
        let t = std::time::Instant::now();
        advance(&mut c, 1);
        for id in c.state.bodies.keys() {
            std::hint::black_box(c.state.motion(*id).unwrap());
        }
        times.push(t.elapsed().as_micros());
    }
    times.sort_unstable();
    println!(
        "1000 awake balls + floor, step and motion extraction, p50 {} us p95 {} us",
        times[150], times[285]
    );
}
