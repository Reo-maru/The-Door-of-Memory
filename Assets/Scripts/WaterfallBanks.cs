using CesiumForUnity;
using UnityEngine;

// Sampled terrain either side of the watercourse. Positions are metres from the foot of the falls.
internal sealed class WaterfallBanks
{
    internal const int Columns = 9, Rows = 11;
    private readonly float[,] ground = new float[Columns, Rows];
    private readonly float[] distances;
    internal readonly float Radius;

    internal WaterfallBanks(JapanWaterfallSite site, float run, float depth)
    {
        Radius = Mathf.Max(31, site.WidthMeters * 1.3f + site.HeightMeters * .66f);
        distances = new[] {-run - depth * 2.5f, -run - depth, -run, -run * .46f, 0, 5, 14, 26, 41, 61, 83};
    }

    internal Vector2 SamplePoint(int x, int z) =>
        new Vector2((x / (Columns - 1f) * 2 - 1) * Radius, distances[z]);

    internal void Read(CesiumSampleHeightResult samples, int start, double baseHeight)
    {
        for (int z = 0; z < Rows; z++)
            for (int x = 0; x < Columns; x++)
            {
                int index = start + z * Columns + x;
                double y = samples.longitudeLatitudeHeightPositions[index].z;
                if (samples.sampleSuccess[index] && !double.IsNaN(y) && !double.IsInfinity(y))
                    ground[x,z] = (float)(y - baseHeight);
                else if (x > 0) ground[x,z] = ground[x-1,z];
                else if (z > 0) ground[x,z] = ground[x,z-1];
            }
    }

    internal float Ground(float x, float z)
    {
        float across = Mathf.Clamp01(x / Radius * .5f + .5f) * (Columns - 1);
        int col = Mathf.Min(Mathf.FloorToInt(across), Columns - 2), row = 0;
        while (row < Rows - 2 && z > distances[row + 1]) row++;
        float near = Mathf.Lerp(ground[col,row], ground[col+1,row], across - col);
        float far = Mathf.Lerp(ground[col,row+1], ground[col+1,row+1], across - col);
        return Mathf.Lerp(near, far, Mathf.InverseLerp(distances[row], distances[row+1], z));
    }

    // Painterly bank vegetation and boulders. Exact tree positions are illustrative. Keep the
    // mapped camera-to-falls corridor open, also for a lookout on the side of the gorge.
    internal void Dress(WaterfallLandmark.Surface surface, JapanWaterfallSite site,
        System.Func<float,float,Vector3> cliff, Vector2 eye, float run)
    {
        var random = new System.Random(340 + Mathf.RoundToInt(site.HeightMeters * 10));
        float Between(float low, float high) => Mathf.Lerp(low, high, (float)random.NextDouble());
        bool NearSightline(Vector3 point, float clearance)
        {
            var position = new Vector2(point.x, point.z);
            bool Near(Vector2 target)
            {
                var line = target - eye;
                float t = Mathf.Clamp01(Vector2.Dot(position-eye, line) / Mathf.Max(1, line.sqrMagnitude));
                return (position - eye - line*t).sqrMagnitude < clearance * clearance;
            }
            return Near(Vector2.zero) || Near(new Vector2(0,-run/2)) || Near(new Vector2(0,-run));
        }
        void Tree(Vector3 root, float height)
        {
            float seed = Between(0, 70), spread = height * Between(.23f, .36f);
            var crownCenter = root + Vector3.up * height * .75f;
            surface.Branch(root - Vector3.up * .22f, crownCenter, height * .044f, height * .015f, seed);
            for (int branch = 0; branch < 6; branch++)
            {
                float angle = branch * 2.40f + seed;
                var direction = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
                var center = crownCenter + direction * (branch == 0 ? 0 : spread * Between(.42f, .8f));
                center.y += branch == 0 ? height * .14f : height * Between(-.15f, .07f);
                if (branch % 2 == 1)
                    surface.Branch(root + Vector3.up * height * Between(.31f,.49f), center, height * .025f, .05f, seed);
                surface.Clump(center, new Vector3(spread * Between(.59f,.91f), height * Between(.12f,.21f),
                    spread * Between(.62f,.93f)), 3, seed + branch * .22f);
            }
        }
        for (int bank = -1; bank <= 1; bank += 2)
        {
            // Asymmetric rim above the feeder stream breaks the skyline and joins the existing slopes.
            for (int j = 0; j < 20; j++)
            {
                float u = .5f + bank * Between(.06f, .49f);
                var root = cliff(u, Between(.055f, .255f));
                if (Mathf.Abs(root.x) > site.WidthMeters * .60f && !NearSightline(root, 4.5f))
                    Tree(root, Between(5.2f, 12.4f));
            }
            // Riparian woods run down both banks; groups and gaps follow the terrain instead of a row.
            for (int j = 0; j < 46; j++)
            {
                float z = Between(-3, 76), x = bank * Between(site.WidthMeters * .6f + 2.5f, Radius * .96f);
                var root = new Vector3(x, Ground(x, z), z);
                float h = Between(3.4f, 10.3f);
                if (NearSightline(root, h * .46f + 1.8f) || (new Vector2(x,z)-eye).sqrMagnitude < 64) continue;
                Tree(root - Vector3.up * .24f, h);
            }
            for (int j = 0; j < 128; j++)
            {
                float z = Between(-1, 74);
                float x = bank * Between(site.WidthMeters * .46f + .6f, Radius);
                var root = new Vector3(x, Ground(x,z) - .13f, z);
                float size = Between(.28f, 1.65f);
                float seed = Between(0, 91);
                if (j % 3 == 0)
                    surface.Clump(root, new Vector3(size * 1.36f, size * .72f, size), 6, seed);
                else
                {
                    if (NearSightline(root, 3)) continue;
                    surface.Clump(root + Vector3.up * .23f, new Vector3(size, size * .63f, size * .92f), 3, seed);
                    for(int leaf=0; leaf<4; leaf++)
                    {
                        float a = leaf * 1.57f + seed;
                        var tip = new Vector3(Mathf.Cos(a) * size * .64f, size * .42f, Mathf.Sin(a) * size * .64f);
                        surface.Clump(root + tip, new Vector3(size*.48f, size*.3f,size*.48f), 3, seed+leaf);
                    }
                }
            }
        }
    }
}
