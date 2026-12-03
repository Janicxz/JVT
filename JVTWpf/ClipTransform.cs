using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace JVTWpf
{
    [DataContract]
    internal sealed class TransformKeyframe
    {
        [DataMember] public double At { get; private set; }
        [DataMember] public double Zoom { get; private set; }
        [DataMember] public double X { get; private set; }
        [DataMember] public double Y { get; private set; }
        internal TransformKeyframe(double at, double zoom, double x, double y) { At = at; Zoom = zoom; X = x; Y = y; }
    }

    [DataContract]
    internal sealed class ClipTransform
    {
        internal const int Maximum = 8;
        [DataMember] public bool Ease { get; private set; }
        [DataMember(Name = "Keyframes")] private TransformKeyframe[] keyframes;
        internal TransformKeyframe[] Keyframes { get { return keyframes == null ? new TransformKeyframe[0] : (TransformKeyframe[])keyframes.Clone(); } }
        internal ClipTransform(IEnumerable<TransformKeyframe> values, bool ease)
        {
            keyframes = values.ToArray();
            Ease = ease;
            Validate();
        }

        internal bool IsIdentity { get { return keyframes.All(k => k.Zoom == 1); } }

        internal void Validate()
        {
            if (keyframes == null || keyframes.Length < 1 || keyframes.Length > Maximum)
                throw Invalid();
            double previous = -1;
            foreach (var k in keyframes)
            {
                if (k == null || !(k.At >= 0 && k.At <= 8640000 && k.At - previous >= 0.000001 && k.Zoom >= 1 && k.Zoom <= 3 &&
                    k.X >= 0 && k.X <= 1 && k.Y >= 0 && k.Y <= 1 &&
                    Math.Abs(k.At - Math.Round(k.At, 6)) < 0.00000005))
                    throw Invalid();
                previous = k.At;
            }
        }

        private static InvalidDataException Invalid()
        { return new InvalidDataException(UiText.Get("Use distinct keyframe times, zoom 100–300%, and centers within the picture.")); }

        internal TransformKeyframe Evaluate(double at)
        {
            if (at <= keyframes[0].At) return keyframes[0];
            for (int i = 1; i < keyframes.Length; i++)
            {
                var b = keyframes[i];
                if (at > b.At) continue;
                var a = keyframes[i - 1];
                var u = (at - a.At) / (b.At - a.At);
                if (Ease) u = u * u * (3 - 2 * u);
                return new TransformKeyframe(at, Blend(a.Zoom, b.Zoom, u), Blend(a.X, b.X, u), Blend(a.Y, b.Y, u));
            }
            return keyframes[keyframes.Length - 1];
        }

        private static double Blend(double a, double b, double u) { return a + (b - a) * u; }

        private string Expression(Func<TransformKeyframe, double> get)
        {
            string result = VideoEffects.N(get(keyframes[keyframes.Length - 1]));
            for (int i = keyframes.Length - 2; i >= 0; i--)
            {
                var a = keyframes[i]; var b = keyframes[i + 1];
                string u = "(clip((t-" + VideoEffects.N(a.At) + ")/" + VideoEffects.N(b.At - a.At) + ",0,1))";
                if (Ease) u = "(" + u + "*" + u + "*(3-2*" + u + "))";
                result = "if(lt(t," + VideoEffects.N(b.At) + ")," + VideoEffects.N(get(a)) + "+(" +
                    VideoEffects.N(get(b) - get(a)) + ")*" + u + "," + result + ")";
            }
            return result;
        }

        internal string Filter(int width, int height)
        {
            // Scale each real input frame at its timestamp, then return to the exact output dimensions.
            // Unlike zoompan this does not synthesize a constant-rate timeline and does not change audio timing.
            double maximum = keyframes.Max(k => k.Zoom);
            if (width <= 0 || height <= 0 || width * maximum > 12288 || height * maximum > 12288 ||
                (double)width * height * maximum * maximum > 64000000)
                throw new InvalidDataException(UiText.Get("Zoom at this resolution is too large. Reduce the zoom or export resolution."));
            string w = width.ToString(CultureInfo.InvariantCulture), h = height.ToString(CultureInfo.InvariantCulture);
            string z = Expression(k => k.Zoom), x = Expression(k => k.X), y = Expression(k => k.Y);
            return "scale=w='ceil(" + w + "*(" + z + ")/2)*2':h='ceil(" + h + "*(" + z +
                ")/2)*2':flags=bicubic:eval=frame,crop=w=" + w + ":h=" + h + ":exact=1:x='floor(max(0,min(iw-ow,iw*(" +
                x + ")-ow/2)))':y='floor(max(0,min(ih-oh,ih*(" + y + ")-oh/2)))',setsar=1";
        }
    }
}
