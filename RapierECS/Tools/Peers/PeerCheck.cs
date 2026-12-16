// Disposable Unity Editor CLI test. Only inputs and digests cross the loopback socket.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Rapier2D;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

public static class PeerCheck
{
    const int Rounds = 64, Steps = 20;
    const int PacketSize = InputFrame.HeaderSize + InputFrame.CommandSize;
    static string Setting(string key) => Environment.GetEnvironmentVariable("RAPIER_TEST_" + key);
    static TcpClient Connect(bool authority)
    {
        if (!authority)
        {
            var client = new TcpClient(AddressFamily.InterNetwork);
            client.Connect(IPAddress.Loopback, int.Parse(Setting("PORT")));
            return client;
        }

        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start(1);
        try
        {
            File.WriteAllText(Setting("READY"), ((IPEndPoint)server.LocalEndpoint).Port.ToString());
            var stop = DateTime.UtcNow.AddSeconds(150);
            while (!server.Pending())
            {
                if (DateTime.UtcNow >= stop) throw new TimeoutException("No prediction peer");
                Thread.Sleep(20);
            }
            return server.AcceptTcpClient();
        }
        finally { server.Stop(); }
    }

    static void Receive(NetworkStream stream, byte[] packet)
    {
        for (int i = 0; i < packet.Length;)
        {
            int n = stream.Read(packet, i, packet.Length - i);
            if (n == 0) throw new EndOfStreamException();
            i += n;
        }
    }

    static void Populate(RapierWorld world)
    {
        world.Spawn(BodySpec.Create(1, new float2(0,-.5f), ColliderSpec.Box(10,.5f), BodyType.Fixed));
        world.Spawn(BodySpec.Create(2, new float2(-1,2), ColliderSpec.Ball(.48f)));
        world.Spawn(BodySpec.Create(3, new float2(1,2), ColliderSpec.Box(.48f,.4f,.02f)));
        var spring = JointSpec.Create(1, 2, 3, JointType.Spring);
        spring.Length = 2;
        world.AddJoint(spring);
        var cloth = SoftSpec.Create(4, SoftType.Grid, new float2(0,4), new float2(2,.52f));
        cloth.Flags = SoftFlags.Fem | SoftFlags.NeverSleep;
        world.AddSoftBody(cloth);
    }

    public static void Run()
    {
        bool authority = Setting("ROLE") == "authority";
        using var world = new RapierWorld();
        Populate(world);
        using var link = Connect(authority);
        link.NoDelay = true;
        link.ReceiveTimeout = link.SendTimeout = 15000;
        using var stream = link.GetStream();
        var history = new CheckpointRing(1);
        var packet = new byte[PacketSize];
        var own = new byte[32];
        var other = new byte[32];
        var encoding = new NativeList<byte>(PacketSize, Allocator.Persistent);
        var commands = new NativeList<PhysicsCommand>(1, Allocator.Persistent);
        var digest = new NativeList<byte>(32, Allocator.Persistent);
        try
        {
            for (int round = 0; round < Rounds; round++)
            {
                ulong tick = (ulong)(round * Steps);
                if (world.Tick != tick) throw new InvalidDataException("Wrong tick");
                commands.Clear();
                if (authority)
                {
                    float x = round % 2 == 0 ? .31f : -.31f;
                    commands.Add(PhysicsCommand.For(2, ActionKind.Impulse, new float2(x, 1 + .125f * (round % 3))));
                    InputFrame.Encode(tick, commands.AsArray(), ref encoding);
                    encoding.AsArray().CopyTo(packet);
                    stream.Write(packet, 0, packet.Length);
                }
                else
                {
                    // Simulate 1 to 12 input ticks of latency, independent of OS timing.
                    history.Capture(world);
                    for (int i = 0; i < 1 + round % 12; i++) world.Step();
                    Receive(stream, packet);
                    encoding.ResizeUninitialized(packet.Length);
                    encoding.AsArray().CopyFrom(packet);
                    InputFrame.Decode(tick, encoding.AsArray(), ref commands);
                    if (commands.Length != 1 || commands[0].Id != 2 || commands[0].Kind != ActionKind.Impulse
                        || math.lengthsq(commands[0].Vector) > 4)
                        throw new InvalidDataException("Unexpected command");
                    if (!history.TryRewind(world, tick)) throw new InvalidOperationException("Checkpoint missing");
                }
                world.Step(commands.AsArray());
                for (int i = 1; i < Steps; i++) world.Step();
                world.Digest(ref digest);
                digest.AsArray().CopyTo(own);
                stream.Write(own, 0, own.Length);
                Receive(stream, other);
                if (!own.AsSpan().SequenceEqual(other))
                    throw new InvalidDataException($"Diverged on tick {world.Tick} {BitConverter.ToString(own)} vs {BitConverter.ToString(other)}");
            }
            Debug.Log($"Peer test passed {world.Tick} ticks, {Rounds} corrections, digest {BitConverter.ToString(own).Replace("-", "")}");
        }
        finally
        {
            encoding.Dispose();
            commands.Dispose();
            digest.Dispose();
        }
    }
}
