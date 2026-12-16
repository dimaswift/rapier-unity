using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Rapier2D
{
    /// <summary>Versioned little-endian command frames. Authenticate, authorize ownership,
    /// enforce game-specific limits and rate-limit peers before accepting their inputs.</summary>
    public static unsafe class InputFrame
    {
        public const int HeaderSize=16, CommandSize=40, MaxCommands=1024;
        const uint Version=0x01325052; // RP2, version 1
        static void Validate(NativeArray<PhysicsCommand> input) {
            if(input.Length>MaxCommands) throw new ArgumentOutOfRangeException(nameof(input));
            for(int i=0;i<input.Length;i++) {
                var c=input[i];
                if(c.Id==0 || (uint)c.Kind>(uint)ActionKind.PidTarget ||
                   !math.all(math.isfinite(c.Vector)) || !math.all(math.isfinite(c.Point)) ||
                   !math.isfinite(c.Value) || (i>0 && c.CompareTo(input[i-1])<=0))
                    throw new ArgumentException("Invalid or noncanonical command frame.");
            }
        }
        static void CheckLayout() {
            if(!BitConverter.IsLittleEndian || sizeof(PhysicsCommand)!=CommandSize)
                throw new PlatformNotSupportedException("Unsupported input layout.");
        }
        public static void Encode(ulong tick,NativeArray<PhysicsCommand> sorted,ref NativeList<byte> destination) {
            CheckLayout(); Validate(sorted);
            destination.ResizeUninitialized(HeaderSize+sorted.Length*CommandSize);
            uint* p=(uint*)destination.GetUnsafePtr();
            p[0]=Version; p[1]=(uint)tick; p[2]=(uint)(tick>>32); p[3]=(uint)sorted.Length;
            if(sorted.Length!=0) UnsafeUtility.MemCpy(p+4,sorted.GetUnsafeReadOnlyPtr(),sorted.Length*CommandSize);
        }
        public static void Decode(ulong expectedTick,NativeArray<byte> bytes,ref NativeList<PhysicsCommand> destination) {
            CheckLayout();
            if(bytes.Length<HeaderSize) throw new ArgumentException("Truncated header.");
            uint* p=(uint*)bytes.GetUnsafeReadOnlyPtr();
            if(p[0]!=Version || (p[1]|((ulong)p[2]<<32))!=expectedTick || p[3]>MaxCommands ||
               bytes.Length!=HeaderSize+(int)p[3]*CommandSize) throw new ArgumentException("Wrong version, tick or frame size.");
            var frame=bytes.GetSubArray(HeaderSize,bytes.Length-HeaderSize).Reinterpret<PhysicsCommand>(1);
            Validate(frame);
            destination.CopyFrom(frame);
        }
    }

    /// <summary>Bounded ring of trusted local checkpoints. Capture before the input tick.
    /// Keep a separate game-state history and command journal for resimulation.</summary>
    public sealed class CheckpointRing
    {
        readonly byte[][] slots;
        readonly ulong[] ticks;
        readonly int[] lengths; // Zero means invalid, retaining memory across rewinds.
        public CheckpointRing(int capacity) {
            if(capacity<=0) throw new ArgumentOutOfRangeException(nameof(capacity));
            slots=new byte[capacity][]; ticks=new ulong[capacity]; lengths=new int[capacity];
        }
        /// <summary>Invalidate all saved ticks. Optionally release retained storage after a large scene.</summary>
        public void Clear(bool releaseBuffers=false) {
            Array.Clear(lengths,0,lengths.Length);
            if(releaseBuffers) Array.Clear(slots,0,slots.Length);
        }
        public void Capture(RapierWorld world) {
            ulong tick=world.Tick; int slot=(int)(tick%(ulong)slots.Length);
            lengths[slot]=world.Save(ref slots[slot]); ticks[slot]=tick;
        }
        public bool TryRewind(RapierWorld world,ulong tick) {
            int slot=(int)(tick%(ulong)slots.Length);
            if(lengths[slot]==0 || ticks[slot]!=tick) return false;
            world.Restore(slots[slot].AsSpan(0,lengths[slot]));
            for(int i=0;i<slots.Length;i++) if(ticks[i]>tick) lengths[i]=0;
            return true;
        }
    }
}
