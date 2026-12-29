using System;

namespace SaltCoop.Core.Protocol
{
    public readonly struct ShotVisual : IMessage
    {
        public readonly byte FromPlayer, Kind, Layer;
        public readonly short Flags, Aux;
        public readonly float X, Y, VX, VY, Size, Rotation, Frame;
        public readonly ushort Token;
        public readonly uint Sequence;
        public readonly bool Grounded, FacingRight;

        public ShotVisual(byte from, byte kind, float x, float y, float vx, float vy, short flags = 0,
            ushort token = 0, uint sequence = 0, byte layer = 0, float size = 1, float rotation = 0,
            float frame = 1, short aux = 0, bool grounded = false, bool facingRight = false)
        {
            FromPlayer = from; Kind = kind; Flags = flags; X = x; Y = y; VX = vx; VY = vy;
            Token = token; Sequence = sequence; Layer = layer; Size = size; Rotation = rotation;
            Frame = frame; Aux = aux; Grounded = grounded; FacingRight = facingRight;
        }

        // Ranged attacks, casting, bolts, incantations, prayers and their secondary emitters.
        public static bool Supported(int kind)
        {
            switch (kind)
            {
                case 0: case 1: case 17: case 32: case 46: case 54: case 63: case 72: case 146:
                case 11: case 21: case 22: case 23: case 24: case 25: case 27: case 28: case 29:
                case 35: case 36: case 42: case 43: case 44: case 51: case 70: case 71: case 73:
                case 74: case 78: case 80: case 81: case 82: case 83: case 104: case 105: case 109:
                case 110: case 117: case 118: case 126: case 128: case 162: case 178: return true;
                default: return false;
            }
        }

        public bool Valid => FromPlayer < 4 && Supported(Kind) && Layer < 8 && Math.Abs(X) < 1000000 && Math.Abs(Y) < 1000000
            && Math.Abs(VX) < 20000 && Math.Abs(VY) < 20000 && Math.Abs(Size) < 20000 && Math.Abs(Rotation) < 10000
            && Math.Abs(Frame) < 10000 && Flags >= -1 && Flags <= 255 && Aux >= -1 && Aux <= 2048;
    }

    // Only the host can confirm a kill. Salt amounts stay on the owning client.
    public readonly struct SaltBat : IMessage
    {
        public readonly byte Player;
        public readonly float X, Y;
        public readonly bool Recovered;

        public SaltBat(byte player, float x, float y, bool recovered)
        {
            Player = player; X = x; Y = y; Recovered = recovered;
        }

        public bool Valid => Player > 0 && Player < 4 && Math.Abs(X) < 1000000 && Math.Abs(Y) < 1000000
            && ((X != 0 && Y != 0) || (!Recovered && X == 0 && Y == 0));
    }
}
