// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text;

namespace LibreMetaverse.Assets
{
    /// <summary>Binary animation data, independent of skeleton and playback state.
    /// Times are seconds and positions are parent-local metres. No loop remapping.</summary>
    public sealed class AnimationData
    {
        public sealed class Track
        {
            public string Name { get; internal set; } = "";
            public int Priority { get; internal set; }
            public (float Time, System.Numerics.Quaternion Value)[] Rotations { get; internal set; } = null!;
            public (float Time, System.Numerics.Vector3 Value)[] Positions { get; internal set; } = null!;
        }

        public sealed class Constraint
        {
            public int Length { get; internal set; }
            public int Type { get; internal set; }
            public string Source { get; internal set; } = "";
            public string Target { get; internal set; } = "";
            public System.Numerics.Vector3 SourceOffset { get; internal set; }
            public System.Numerics.Vector3 TargetOffset { get; internal set; }
            public System.Numerics.Vector3 Direction { get; internal set; }
            public System.Numerics.Vector4 Ease { get; internal set; }
        }

        public bool Legacy { get; }
        public int Priority { get; }
        public float Length { get; }
        public string Expression { get; }
        public float InPoint { get; }
        public float OutPoint { get; }
        public bool Loop { get; }
        public float EaseIn { get; }
        public float EaseOut { get; }
        public int Hand { get; }
        public Track[] Tracks { get; }
        public Constraint[] Constraints { get; }

        public static float Decode(ushort raw, float low, float high)
        {
            double step = ((double)high - low) / 65535;
            double value = low + raw * step;
            return Math.Abs(value) < step ? 0 : (float)value;
        }

        public static System.Numerics.Quaternion Rotation(double x, double y, double z) =>
            new System.Numerics.Quaternion((float)x, (float)y, (float)z,
                (float)Math.Sqrt(Math.Max(0, 1 - x*x - y*y - z*z)));

        /// <summary>Read version 1.0 or 0.1. Throws InvalidDataException for malformed records.</summary>
        public AnimationData(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            int cursor = 0;
            int Take(int count)
            {
                if (count > bytes.Length - cursor) throw new InvalidDataException("Truncated animation");
                cursor += count;
                return cursor - count;
            }
            ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(Take(2)));
            int Int() => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Take(4)));
            float Real()
            {
                int bits = Int();
                float f;
                unsafe { f = *(float*)&bits; }
                return !float.IsNaN(f) && !float.IsInfinity(f) ? f : throw new InvalidDataException("Non-finite animation field");
            }
            string Text(int width = 0)
            {
                int start = cursor;
                int end = Array.IndexOf(bytes, (byte)0, start, width == 0 ? bytes.Length-start : Math.Min(width, bytes.Length-start));
                if (end < 0 && width == 0) throw new InvalidDataException("Unterminated string");
                Take(width == 0 ? end-start+1 : width);
                return Encoding.UTF8.GetString(bytes, start, end < 0 ? width : end-start);
            }
            int ReadPriority()
            {
                int priority = Int();
                return priority >= -1 ? priority : throw new InvalidDataException("Invalid priority");
            }
            int countVersion = Int();
            Legacy = countVersion == 65536;
            if (!Legacy && countVersion != 1) throw new InvalidDataException("Unsupported animation version");
            Priority = ReadPriority();
            Length = Real();
            Expression = Text();
            InPoint = Real();
            OutPoint = Real();
            Loop = Int() != 0;
            EaseIn = Real();
            EaseOut = Real();
            Hand = Int();
            int count = Int();
            if (Length > 60 || (uint)Hand > 14 || count < 1 || count > 216)
                throw new InvalidDataException("Invalid animation header");

            int Keys()
            {
                int n = Int();
                if ((uint)n > (bytes.Length-cursor)/(Legacy ? 16 : 8)) throw new InvalidDataException("Invalid key count");
                return n;
            }
            float Time() => Legacy ? Real() : Decode(U16(), 0, Length);
            float Position() => Legacy ? Math.Min(5, Math.Max(-5, Real())) : Decode(U16(), -5, 5);
            System.Numerics.Vector3 Point() => new System.Numerics.Vector3(Real(), Real(), Real());
            double Component()
            {
                int v = 2 * U16() - 65535;
                return Math.Abs(v) < 2 ? 0 : v / 65535d;
            }
            Tracks = new Track[count];
            for (int j = 0; j < count; ++j)
            {
                var t = Tracks[j] = new Track { Name = Text(), Priority = ReadPriority() };
                t.Rotations = new (float, System.Numerics.Quaternion)[Keys()];
                for (int i = 0; i < t.Rotations.Length; ++i)
                {
                    float time = Time();
                    if (!Legacy && (time < 0 || time > Length)) throw new InvalidDataException("Invalid rotation time");
                    if (Legacy)
                    {
                        var r = Point() * (float)(Math.PI / 180);
                        t.Rotations[i] = (time,
                            System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, r.X) *
                            System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, r.Y) *
                            System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, r.Z));
                    }
                    else t.Rotations[i] = (time, Rotation(Component(), Component(), Component()));
                }
                t.Positions = new (float, System.Numerics.Vector3)[Keys()];
                for (int i = 0; i < t.Positions.Length; ++i)
                    t.Positions[i] = (Time(), new System.Numerics.Vector3(Position(), Position(), Position()));
            }
            int size = Int();
            Constraints = new Constraint[size >= 0 && size <= 10 ? size : 0];
            for (int i = 0; i < Constraints.Length; ++i)
            {
                var c = Constraints[i] = new Constraint
                {
                    Length = bytes[Take(1)], Type = bytes[Take(1)], Source = Text(16), SourceOffset = Point(),
                    Target = Text(16), TargetOffset = Point(), Direction = Point(),
                    Ease = new System.Numerics.Vector4(Real(), Real(), Real(), Real())
                };
                if (c.Type > 1 || c.Length > count) throw new InvalidDataException("Invalid animation constraint");
            }
        }
    }
}
