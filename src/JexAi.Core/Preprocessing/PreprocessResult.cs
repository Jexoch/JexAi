using Microsoft.ML.OnnxRuntime.Tensors;
using System;
using System.Collections.Generic;
using System.Text;

namespace JexAi.Core.Preprocessing
{
    public sealed record PreprocessResult(DenseTensor<float> Tensor, int OriginalWidth, int OriginalHeight, float Scale, int PadX, int PadY);
}
