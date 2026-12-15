using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.ML.OnnxRuntime.Tensors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace JexAi.Core.Preprocessing
{
    public class YoloPreProcessor
    {
        public const int InputSize = 640;

        public PreprocessResult Process(Image<Rgb24> image)
        {
            int origW = image.Width;
            int origH = image.Height;
            float scale = Math.Min((float)InputSize / origW, (float)InputSize / origH);
            int newW = (int)Math.Round(origW * scale);
            int newH = (int)Math.Round(origH * scale);
            Size newSize = new Size((int)newW, (int)newH);
            int padx = (InputSize - newW) / 2;
            int pady = (InputSize - newH) / 2;
            using var resized = image.Clone(ctx => ctx.Resize(newSize));
            using var canvas = new Image<Rgb24>(InputSize, InputSize, new Rgb24(114, 114, 114));
            canvas.Mutate(ctx => ctx.DrawImage(resized, new Point(padx, pady), 1f));
            var tensor = new DenseTensor<float>(new[] { 1, 3, InputSize, InputSize });
            for (int y = 0; y < InputSize; y++)
            {
                for (int x = 0; x < InputSize; x++)
                {
                    var pixel = canvas[x, y];
                    tensor[0, 0, y, x] = pixel.R / 255f;
                    tensor[0, 1, y, x] = pixel.G / 255f;
                    tensor[0, 2, y, x] = pixel.B / 255f;
                }
            }
            return new PreprocessResult(tensor, origW, origH, scale, padx, pady);
        }
    }
}
