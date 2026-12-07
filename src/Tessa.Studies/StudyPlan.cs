using System.Text.Json.Nodes;

namespace Tessa.Studies;

// One run of a study: grid point × realization (both 0-based here, 1-based in names), with
// its folder name and the realization's seeds.
public sealed record PlannedRun(string Id, int Point, int Realization, IReadOnlyList<JsonNode> Values, RealizationSeeds Seeds);

// The seeds of one realization, shared by all grid points (paired comparisons, as in the
// paper's simulation set): the run (solver) seed, the orientation sampler's seed and, for
// regenerated geometry, the tessellation's seed.
public sealed record RealizationSeeds(int Run, uint Orientations, int Tessellation);

// The runs of a study, realization by realization (an interrupted study has every grid
// point of its first realizations).
public sealed record StudyPlan(StudyDefinition Definition, int Seed, bool SeedWasRandom, IReadOnlyList<PlannedRun> Runs)
{
    public int PointCount => Definition.Points().Count;

    public static StudyPlan Create(StudyDefinition definition, int seed, bool seedWasRandom = false)
    {
        var points = definition.Points();
        int width = Math.Max(2, definition.Realizations.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        var runs = new List<PlannedRun>(points.Count * definition.Realizations);
        for (int r = 0; r < definition.Realizations; r++)
        {
            var seeds = new RealizationSeeds(
                StudySeeds.Derive(seed, r, 1),
                (uint)StudySeeds.Derive(seed, r, 2),
                StudySeeds.Derive(seed, r, 3));
            for (int p = 0; p < points.Count; p++)
            {
                var parts = definition.Grid.Select((axis, i) => $"{axis.Label}-{StudyDefinition.FolderValue(points[p][i])}")
                    .Append("r" + (r + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width, '0'));
                runs.Add(new PlannedRun(string.Join("_", parts), p, r, points[p], seeds));
            }
        }
        return new StudyPlan(definition, seed, seedWasRandom, runs);
    }
}

// Seeds derived from the study seed with SplitMix64 (Steele, Lea, Flood 2014): a different,
// well-mixed stream for each realization and purpose.
public static class StudySeeds
{
    public static int Derive(int studySeed, int realization, int stream)
    {
        ulong z = (ulong)(uint)studySeed * 0x9E3779B97F4A7C15UL
                  ^ ((ulong)(uint)realization << 20)
                  ^ (ulong)(uint)stream;
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (int)(z & 0x7FFFFFFF);
    }
}
