using System.Reflection;

internal readonly record struct Pixel(int X, int Y);
internal readonly record struct FishRing(Pixel Center, bool IsRed);

internal static class Resources
{
    public static byte[] Read(string name)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"WestFishing.Assets.{name}.bin")
            ?? throw new InvalidOperationException($"Missing detector data: {name}");
        byte[] data = new byte[checked((int)stream.Length)];
        stream.ReadExactly(data);
        return data;
    }
}

internal sealed class Vision
{
    public const int WIDTH = 960;
    public const int HEIGHT = 540;
    public const int FRAME_BYTES = WIDTH * HEIGHT * 4;
    private const int GRID = 6;
    private const int RING_SAMPLES = 32;
    private const int OVERLAY_EDGE_FIRST_ROW = 34;
    private const int OVERLAY_EDGE_LAST_ROW = 38;
    private const int OVERLAY_MATCH_COLUMNS = 55;
    private const int RING_ICON_RANGE = 13;
    private const int RING_ICON_MIN_PIXELS = 9;
    private const int SPLASH_LEFT = 330;
    private const int SPLASH_TOP = 150;
    private const int SPLASH_WIDTH = 215;
    private const int SPLASH_HEIGHT = 207;
    private const int SPLASH_TILES = 64;
    private const int SPLASH_NEIGHBORHOOD = 25;
    private const int MAX_SPLASH_PIXELS = 550;
    private const double PROMPT_THRESHOLD = 0.79;
    private const double CURSOR_THRESHOLD = 0.70;
    private const double CURSOR_EDGE_THRESHOLD = 47;
    private static readonly Pixel[] _votesOffset = [.. MakeRingOffsets(42), .. MakeRingOffsets(50)];
    private static readonly int[] _radii = [39, 42, 44, 47, 50, 53, 56];
    private static readonly Pixel[][] _ringOffsets = _radii.Select(MakeRingOffsets).ToArray();
    private static readonly Pixel[] _cursorWhite = [new(7, 9), new(6, 12), new(7, 15), new(7, 18),
        new(10, 21), new(14, 22), new(18, 15), new(19, 17), new(18, 20), new(13, 11)];
    private static readonly Pixel[] _cursorHoleEdge = [new(13, 14), new(11, 15), new(10, 17), new(11, 19),
        new(13, 20), new(15, 20), new(16, 19), new(16, 17), new(15, 15)];
    private static readonly Pixel[] _cursorOutline = [new(3, 5), new(3, 8), new(4, 12), new(4, 16),
        new(11, 6), new(15, 8), new(20, 10), new(21, 14), new(21, 18)];
    private readonly Pattern _cast = new("cast", 70, 37);
    private readonly Pattern _catch = new("catch", 91, 37);
    private readonly Pattern _escaped = new("escaped", 247, 21);
    private readonly CursorShape[] _cursors = [new(1f), new(0.85f)];
    private readonly byte[] _water = new byte[SPLASH_WIDTH * SPLASH_HEIGHT];
    private readonly int[] _votes = new int[WIDTH / GRID * (HEIGHT / GRID)];
    private bool _hasWater;
    private long _waterAt;

    public void ResetSplash()
    {
        _hasWater = false;
    }

    public bool IsReady(ReadOnlySpan<byte> pixels)
    {
        return MatchPrompt(pixels, _cast, 445, 314) >= PROMPT_THRESHOLD;
    }

    public bool IsCaught(ReadOnlySpan<byte> pixels)
    {
        return MatchPrompt(pixels, _catch, 434, 314) >= PROMPT_THRESHOLD;
    }

    public bool IsEscaped(ReadOnlySpan<byte> pixels)
    {
        return MatchPrompt(pixels, _escaped, 358, 150) >= PROMPT_THRESHOLD;
    }

    public bool IsReelingOverlay(ReadOnlySpan<byte> pixels)
    {
        for (int row = OVERLAY_EDGE_FIRST_ROW; row <= OVERLAY_EDGE_LAST_ROW; row++)
        {
            int matches = 0;
            for (int x = 32; x < 784; x += 8)
            {
                int above = Brightness(pixels, x, row - 4) + Brightness(pixels, x, row - 3) + Brightness(pixels, x, row - 2);
                int below = Brightness(pixels, x, row + 1) + Brightness(pixels, x, row + 2) + Brightness(pixels, x, row + 3);
                int difference = below - above;
                if (difference < 15 || difference * 100 < above * 8)
                {
                    continue;
                }

                int before = Brightness(pixels, x, row - 2) + Brightness(pixels, x, row - 1);
                int edge = Brightness(pixels, x, row);
                int after = edge + Brightness(pixels, x, row + 1);
                int previousBefore = Brightness(pixels, x, row - 3) + Brightness(pixels, x, row - 2);
                int previousAfter = Brightness(pixels, x, row - 1) + edge;
                if (Math.Max(after - before, previousAfter - previousBefore) >= 6)
                {
                    matches++;
                    if (matches >= OVERLAY_MATCH_COLUMNS)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public bool HasSplash(ReadOnlySpan<byte> pixels, long milliseconds)
    {
        if (_hasWater && milliseconds - _waterAt < 62)
        {
            return false;
        }

        Span<int> tiles = stackalloc int[SPLASH_TILES];
        tiles.Clear();
        int changed = 0;
        bool compare = _hasWater && milliseconds - _waterAt < 160;

        for (int y = 0; y < SPLASH_HEIGHT; y += 2)
        {
            for (int x = 0; x < SPLASH_WIDTH; x += 2)
            {
                int waterIndex = y * SPLASH_WIDTH + x;
                int index = ((y + SPLASH_TOP) * WIDTH + x + SPLASH_LEFT) * 4;
                int blue = pixels[index];
                int green = pixels[index + 1];
                int red = pixels[index + 2];
                int difference = green - _water[waterIndex];
                _water[waterIndex] = (byte)green;

                if (compare && difference > 20 && green > 105 && red > 34 && blue > red + 25 && blue < green + 75)
                {
                    int tile = (y / 28) * 8 + x / 28;
                    tiles[tile]++;
                    changed++;
                }
            }
        }

        _waterAt = milliseconds;
        _hasWater = true;
        if (changed < SPLASH_NEIGHBORHOOD || changed > MAX_SPLASH_PIXELS)
        {
            return false;
        }

        for (int row = 0; row < 7; row++)
        {
            for (int column = 0; column < 7; column++)
            {
                int tile = row * 8 + column;
                if (tiles[tile] + tiles[tile + 1] + tiles[tile + 8] + tiles[tile + 9] >= SPLASH_NEIGHBORHOOD)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public FishRing? FindRing(ReadOnlySpan<byte> pixels, FishRing? previous)
    {
        int bestScore = 0;
        FishRing? bestRing = null;
        if (previous is FishRing last)
        {
            EvaluateNear(pixels, last.Center, 18, ref bestScore, ref bestRing);

            if (bestScore >= 27)
            {
                return bestRing;
            }
        }

        Array.Clear(_votes);
        int cellsWide = WIDTH / GRID;
        int cellsHigh = HEIGHT / GRID;

        for (int y = 34; y < HEIGHT - 25; y += 2)
        {
            for (int x = 78; x < WIDTH - 78; x += 2)
            {
                if (GetArcColor(pixels, (y * WIDTH + x) * 4) == ArcColor.None)
                {
                    continue;
                }

                foreach (Pixel offset in _votesOffset)
                {
                    int column = (x - offset.X) / GRID;
                    int row = (y - offset.Y) / GRID;

                    if (column > 3 && column < cellsWide - 4 && row > 3 && row < cellsHigh - 4)
                    {
                        _votes[row * cellsWide + column]++;
                    }
                }
            }
        }

        for (int candidate = 0; candidate < 8; candidate++)
        {
            int peak = Array.IndexOf(_votes, _votes.Max());

            if (_votes[peak] < 5)
            {
                break;
            }

            int column = peak % cellsWide;
            int row = peak / cellsWide;
            Pixel center = new(column * GRID + GRID / 2, row * GRID + GRID / 2);
            EvaluateNear(pixels, center, 8, ref bestScore, ref bestRing);

            if (bestScore >= 27)
            {
                break;
            }

            for (int y = row - 2; y <= row + 2; y++)
            {
                Array.Clear(_votes, y * cellsWide + column - 2, 5);
            }
        }

        return bestScore >= 21 ? bestRing : null;
    }

    public Pixel? FindCursor(ReadOnlySpan<byte> pixels, Pixel hint, int range)
    {
        double best = double.NegativeInfinity;
        Pixel? point = null;

        foreach (CursorShape shape in _cursors)
        {
            int left = Math.Max(0, hint.X - range);
            int right = Math.Min(WIDTH - shape.Pattern.Width, hint.X + range);
            int top = Math.Max(0, hint.Y - range);
            int bottom = Math.Min(HEIGHT - shape.Pattern.Height, hint.Y + range);

            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    if (Brightness(pixels, x + shape.White[0].X, y + shape.White[0].Y) < 190
                        || Brightness(pixels, x + shape.White[2].X, y + shape.White[2].Y) < 190
                        || Brightness(pixels, x + shape.White[7].X, y + shape.White[7].Y) < 165)
                    {
                        continue;
                    }

                    double pattern = shape.Pattern.Score(pixels, x, y);
                    double white = AverageAt(pixels, x, y, shape.White);
                    double holeContrast = white - AverageAt(pixels, x, y, shape.HoleEdge);
                    double outlineContrast = white - AverageAt(pixels, x, y, shape.Outline);
                    double edge = Math.Min(holeContrast, outlineContrast);

                    if (pattern < CURSOR_THRESHOLD && (white < 225 || edge < CURSOR_EDGE_THRESHOLD))
                    {
                        continue;
                    }

                    Pixel tip = new(x + shape.Tip.X, y + shape.Tip.Y);
                    double distance = Math.Abs(tip.X - hint.X) + Math.Abs(tip.Y - hint.Y);
                    double score = 0.65 * pattern + Math.Clamp(edge / 110, 0, 1) - 0.0007 * Math.Min(distance, 300);

                    if (score > best)
                    {
                        best = score;
                        point = tip;
                    }
                }
            }
        }

        return point;
    }

    private static double AverageAt(ReadOnlySpan<byte> pixels, int x, int y, Pixel[] offsets)
    {
        int sum = 0;
        foreach (Pixel offset in offsets)
        {
            sum += Brightness(pixels, x + offset.X, y + offset.Y);
        }

        return (double)sum / offsets.Length;
    }

    private static double MatchPrompt(ReadOnlySpan<byte> pixels, Pattern pattern, int x, int y)
    {
        double result = 0;

        for (int offsetY = -4; offsetY <= 4; offsetY++)
        {
            for (int offsetX = -4; offsetX <= 4; offsetX++)
            {
                result = Math.Max(result, pattern.Score(pixels, x + offsetX, y + offsetY));
            }
        }

        return result;
    }

    private static void EvaluateNear(ReadOnlySpan<byte> pixels, Pixel center, int range, ref int bestScore, ref FishRing? bestRing)
    {
        for (int y = Math.Max(57, center.Y - range); y <= Math.Min(HEIGHT - 58, center.Y + range); y += 3)
        {
            for (int x = Math.Max(57, center.X - range); x <= Math.Min(WIDTH - 58, center.X + range); x += 3)
            {
                foreach (Pixel[] offsets in _ringOffsets)
                {
                    int arc = 0;
                    int green = 0;
                    int red = 0;

                    foreach (Pixel offset in offsets)
                    {
                        int sampleX = x + offset.X;
                        int sampleY = y + offset.Y;
                        int index = (sampleY * WIDTH + sampleX) * 4;

                        ArcColor color = GetArcColor(pixels, index);
                        if (color == ArcColor.Green)
                        {
                            green++;
                            arc++;
                        }
                        else if (color == ArcColor.Red)
                        {
                            red++;
                            arc++;
                        }
                        else if (pixels[index + 1] >= 159 && pixels[index + 2] >= 139 && pixels[index] >= 126)
                        {
                            arc++;
                        }
                    }

                    if ((green >= 1 || red >= 3) && arc > bestScore && HasBrightRingIcon(pixels, x, y))
                    {
                        bestScore = arc;
                        bestRing = new FishRing(new Pixel(x, y), red >= 3 && red > green);
                    }
                }
            }
        }
    }

    private static bool HasBrightRingIcon(ReadOnlySpan<byte> pixels, int centerX, int centerY)
    {
        int count = 0;
        for (int y = centerY - RING_ICON_RANGE; y <= centerY + RING_ICON_RANGE; y += 2)
        {
            for (int x = centerX - RING_ICON_RANGE; x <= centerX + RING_ICON_RANGE; x += 2)
            {
                int index = (y * WIDTH + x) * 4;
                int low = Math.Min(pixels[index], Math.Min(pixels[index + 1], pixels[index + 2]));
                int high = Math.Max(pixels[index], Math.Max(pixels[index + 1], pixels[index + 2]));
                if (low > 175 && high - low < 80 && ++count >= RING_ICON_MIN_PIXELS)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ArcColor GetArcColor(ReadOnlySpan<byte> pixels, int index)
    {
        int blue = pixels[index];
        int green = pixels[index + 1];
        int red = pixels[index + 2];
        if (green >= 159 && green - blue >= 90 && red - blue >= 68 && green - red >= 8 && green - red <= 125)
        {
            return ArcColor.Green;
        }

        return red >= 178 && green <= 78 && blue <= 97 && red - Math.Max(green, blue) >= 122 ? ArcColor.Red : ArcColor.None;
    }

    private static Pixel[] MakeRingOffsets(int radius)
    {
        Pixel[] result = new Pixel[RING_SAMPLES];

        for (int i = 0; i < result.Length; i++)
        {
            double angle = 2 * Math.PI * i / result.Length;
            result[i] = new Pixel((int)Math.Round(radius * Math.Cos(angle)), (int)Math.Round(radius * Math.Sin(angle)));
        }

        return result;
    }

    private static int Brightness(ReadOnlySpan<byte> pixels, int x, int y)
    {
        int index = (y * WIDTH + x) * 4;
        return (pixels[index] * 29 + pixels[index + 1] * 150 + pixels[index + 2] * 77) >> 8;
    }

    private enum ArcColor : byte
    {
        None,
        Green,
        Red
    }

    private sealed class CursorShape
    {
        public CursorShape(float scale)
        {
            Pattern = new Pattern("cursor", 25, 27, scale);
            White = _cursorWhite.Select(point => Scale(point, scale)).ToArray();
            HoleEdge = _cursorHoleEdge.Select(point => Scale(point, scale)).ToArray();
            Outline = _cursorOutline.Select(point => Scale(point, scale)).ToArray();
            Tip = Scale(new Pixel(2, 4), scale);
        }

        public Pattern Pattern { get; }
        public Pixel[] White { get; }
        public Pixel[] HoleEdge { get; }
        public Pixel[] Outline { get; }
        public Pixel Tip { get; }

        private static Pixel Scale(Pixel point, float scale)
        {
            return new Pixel((int)MathF.Round(point.X * scale), (int)MathF.Round(point.Y * scale));
        }
    }

    private sealed class Pattern
    {
        private readonly Sample[] _samples;
        private readonly double _norm;

        public Pattern(string name, int width, int height, float scale = 1)
        {
            Width = (int)MathF.Ceiling(width * scale);
            Height = (int)MathF.Ceiling(height * scale);
            byte[] pattern = Resources.Read(name);
            int step = name == "cursor" ? 2 : 3;
            List<Sample> samples = [];

            for (int y = 0; y < height; y += step)
            {
                for (int x = 0; x < width; x += step)
                {
                    samples.Add(new Sample((int)MathF.Round(x * scale), (int)MathF.Round(y * scale), pattern[y * width + x]));
                }
            }

            double mean = samples.Average(sample => sample.Value);
            _samples = samples.Select(sample => sample with { Value = sample.Value - mean }).ToArray();
            _norm = Math.Sqrt(_samples.Sum(sample => sample.Value * sample.Value));
        }

        public int Width { get; }
        public int Height { get; }

        public double Score(ReadOnlySpan<byte> pixels, int x, int y)
        {
            double dot = 0;
            int sum = 0;
            int sumSquared = 0;

            foreach (Sample sample in _samples)
            {
                int value = Brightness(pixels, x + sample.X, y + sample.Y);
                sum += value;
                sumSquared += value * value;
                dot += value * sample.Value;
            }

            double variance = sumSquared - (double)sum * sum / _samples.Length;
            return variance > 0 ? dot / (Math.Sqrt(variance) * _norm) : 0;
        }

        private readonly record struct Sample(int X, int Y, double Value);
    }
}
