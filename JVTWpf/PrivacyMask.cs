using System;
using System.IO;
using System.Runtime.Serialization;

namespace JVTWpf
{
    [DataContract]
    internal sealed class PrivacyMask
    {
        internal static readonly string[] Modes = { "Solid", "Blur", "Pixelate" };
        internal const int Maximum = 8;
        [DataMember] public double X { get; private set; }
        [DataMember] public double Y { get; private set; }
        [DataMember] public double Width { get; private set; }
        [DataMember] public double Height { get; private set; }
        [DataMember] public double Start { get; private set; }
        [DataMember] public double End { get; private set; }
        [DataMember] public string Mode { get; private set; }
        [DataMember] public int Strength { get; private set; }

        internal PrivacyMask(double x, double y, double width, double height, double start, double end, string mode, int strength)
        {
            X = x; Y = y; Width = width; Height = height; Start = start; End = end; Mode = mode; Strength = strength;
        }

        internal void Validate()
        {
            if (!(X >= 0 && Y >= 0 && Width >= .005 && Height >= .005 && X + Width <= 1.000000001 && Y + Height <= 1.000000001 &&
                Start >= 0 && End > Start && End <= TimeSpan.MaxValue.TotalSeconds) ||
                Array.IndexOf(Modes, Mode) < 0 || Strength < 1 || Strength > 40)
                throw new InvalidDataException(UiText.Get("Use an in-bounds mask, a valid time range, and strength 1–40."));
        }

        // All coordinates target the post-crop, post-padding canvas. Pixel boundaries round outward.
        internal string ApplyFilter(int index, double duration)
        {
            string tag = "jvtmask" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string left = VideoEffects.N(X), top = VideoEffects.N(Y);
            string right = VideoEffects.N(Math.Min(1, X + Width)), bottom = VideoEffects.N(Math.Min(1, Y + Height));
            string timing = "gte(t," + VideoEffects.N(Start) + ")*lt(t," + VideoEffects.N(Math.Min(End, duration)) + ")";
            if (Mode == "Solid")
                return ",drawbox=x='floor(iw*" + left + ")':y='floor(ih*" + top + ")':w='ceil(iw*" + right +
                    ")-floor(iw*" + left + ")':h='ceil(ih*" + bottom + ")-floor(ih*" + top + ")':color=black:t=fill:enable='" + timing + "'";

            string n = Strength.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string effect = Mode == "Blur" ? "boxblur=luma_radius='min(" + n + ",floor(min(w,h)/2))':luma_power=2"
                : "pixelize=w=" + n + ":h=" + n + ":mode=avg";
            return ",split=2[" + tag + "base][" + tag + "area];[" + tag + "area]crop=w='ceil(iw*" + right +
                ")-floor(iw*" + left + ")':h='ceil(ih*" + bottom + ")-floor(ih*" + top +
                ")':x='floor(iw*" + left + ")':y='floor(ih*" + top + ")':exact=1," + effect +
                "[" + tag + "fx];[" + tag + "base][" + tag + "fx]overlay=x='floor(main_w*" + left +
                ")':y='floor(main_h*" + top + ")':format=yuv444:enable='" + timing + "'";
        }
    }
}
