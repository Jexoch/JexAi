using System;
using System.Collections.Generic;
using System.Text;

namespace JexAi.Core.Models
{
    public sealed record DetectionResult
         (int ClassId, string ClassName, float Confidence, float X1, float Y1, float X2, float Y2)
    {
        public float Width => Math.Max(0f, X2 - X1);
        public float Height => Math.Max(0f, Y2 - Y1);
        public float Area => Width * Height;

    }
}
