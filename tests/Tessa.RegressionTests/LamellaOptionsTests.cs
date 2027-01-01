using Tessa.Config;
using Tessa.RegressionTests.Support;
using Tessa.Solver;

namespace Tessa.RegressionTests;

// model.lamellae: the lamella model options. With every option at its default the output is
// the reference output; each option does what docs/03-model-options.md says.
public sealed class LamellaOptionsTests
{
    // A regime with many thin lamellae per grain, where the spacing processes differ.
    internal static AppConfig ThinLamellae(LamellaOptions options) => FixtureCase.BaseConfig() with
    {
        MaxLamellaePerCell = 8,
        MinLamellaWidth = 0.005,
        MaxLamellaWidth = 0.2,
        MinDistanceAmongLamellae = 0.005,
        GrowthRates = Enumerable.Repeat(1.0, 8).ToList(),
        Model = new ModelOptions { Lamellae = options },
    };

    internal static List<Cell> Run(AppConfig config, int seed = 42)
    {
        var cells = FixtureCase.Medium.BuildCells(config);
        FixtureCase.Solve(config, cells, seed);
        return cells;
    }

    [Fact]
    public void DefaultOptionsGiveTheReferenceOutput()
    {
        var reference = FixtureCase.BaseConfig();
        var explicitDefaults = reference with { Model = new ModelOptions { Lamellae = new LamellaOptions() } };
        Assert.True(explicitDefaults.Model.IsReferenceModel);
        Snapshot.Match("medium-base-deterministic-seed42", FixtureCase.ToSnapshot(Run(explicitDefaults)));
        // Parameters of processes that are off change nothing either.
        var unused = reference with
        {
            Model = new ModelOptions { Lamellae = new LamellaOptions { SpacingJitter = 0.5, ClusterCount = 3, ClusterSpread = 0.2 } },
        };
        Assert.Equal(FixtureCase.ToSnapshot(Run(reference)).ToJsonString(), FixtureCase.ToSnapshot(Run(unused)).ToJsonString());
    }

    // ── spacing ──────────────────────────────────────────────────────────────

    // CV of the gaps between consecutive centres, per grain with three or more lamellae.
    private static List<double> GapCvs(IEnumerable<Cell> cells) => cells
        .Where(c => c.Lamellae.Count >= 3)
        .Select(c =>
        {
            var gaps = c.Lamellae.Zip(c.Lamellae.Skip(1), (a, b) => b.Center - a.Center).ToList();
            double mean = gaps.Average();
            return Math.Sqrt(gaps.Sum(g => (g - mean) * (g - mean)) / gaps.Count) / mean;
        })
        .ToList();

    private static double Median(List<double> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    [Fact]
    public void SpacingProcessesOrderTheGapVariability()
    {
        var rsa = GapCvs(Run(ThinLamellae(new LamellaOptions())));
        var regular = GapCvs(Run(ThinLamellae(new LamellaOptions { Spacing = LamellaSpacing.Regular, SpacingJitter = 0.05 })));
        var clustered = GapCvs(Run(ThinLamellae(new LamellaOptions { Spacing = LamellaSpacing.Clustered, ClusterCount = 2, ClusterSpread = 0.08 })));
        Assert.True(rsa.Count >= 5 && regular.Count >= 5 && clustered.Count >= 5, $"{rsa.Count} {regular.Count} {clustered.Count}");
        Assert.True(Median(regular) < Median(rsa), $"regular {Median(regular)} vs rsa {Median(rsa)}");
        Assert.True(Median(clustered) > Median(rsa), $"clustered {Median(clustered)} vs rsa {Median(rsa)}");
    }

    [Theory]
    [InlineData(LamellaSpacing.Regular)]
    [InlineData(LamellaSpacing.Clustered)]
    public void SpacingKeepsTheHardCoreTheVolumeAndTheSeed(LamellaSpacing spacing)
    {
        var config = ThinLamellae(new LamellaOptions { Spacing = spacing, ClusterSpread = 0.05 });
        var cells = Run(config);
        var reference = Run(ThinLamellae(new LamellaOptions()));
        foreach (var cell in cells.Where(c => c.Lamellae.Count > 0))
        {
            for (int k = 1; k < cell.Lamellae.Count; k++)
            {
                var (a, b) = (cell.Lamellae[k - 1], cell.Lamellae[k]);
                Assert.True(b.Center - b.Width - (a.Center + a.Width) >= cell.MinDistanceAmongLamellae - 1e-12);
            }
            Assert.True(cell.Lamellae[0].Center - cell.Lamellae[0].Width >= cell.A);
            Assert.True(cell.Lamellae[^1].Center + cell.Lamellae[^1].Width <= cell.B);
        }
        // The twinned volume is matched as well as with the reference spacing.
        Assert.True(MaxRelativeVolumeError(cells) <= Math.Max(0.05, MaxRelativeVolumeError(reference)) + 1e-12);
        // Determinism: the seed fixes the realisation.
        Assert.Equal(FixtureCase.ToSnapshot(cells).ToJsonString(), FixtureCase.ToSnapshot(Run(config)).ToJsonString());
        Assert.NotEqual(FixtureCase.ToSnapshot(cells).ToJsonString(), FixtureCase.ToSnapshot(Run(config, seed: 7)).ToJsonString());
    }

    // ── count law ────────────────────────────────────────────────────────────

    // Least-squares slope of ln(count) on ln(Feret length) over twinned grains.
    private static double CountSlope(IEnumerable<Cell> cells)
    {
        var points = cells.Where(c => c.Lamellae.Count > 0)
            .Select(c => (X: Math.Log(Math.Abs(c.B - c.A)), Y: Math.Log(c.Lamellae.Count))).ToList();
        double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
        return points.Sum(p => (p.X - mx) * (p.Y - my)) / points.Sum(p => (p.X - mx) * (p.X - mx));
    }

    [Fact]
    public void SizePowerCountGrowsWithGrainSize()
    {
        double Slope(double a, int seed) => CountSlope(Run(ThinLamellae(new LamellaOptions
        {
            CountLaw = LamellaCountLaw.SizePower, CountMean = 3, CountSizeExponent = a,
        }), seed));
        double[] seeds = [1, 2, 3, 4, 5, 6];
        double flat = seeds.Average(s => Slope(0, (int)s));
        double steep = seeds.Average(s => Slope(3, (int)s));
        Assert.True(steep > flat + 0.5, $"slope with a = 3: {steep}, a = 0: {flat}");

        // The count follows the law; the widths still meet the target volume.
        var cells = Run(ThinLamellae(new LamellaOptions { CountLaw = LamellaCountLaw.SizePower, CountMean = 3, CountSizeExponent = 3 }));
        var reference = Run(ThinLamellae(new LamellaOptions()));
        Assert.True(MaxRelativeVolumeError(cells) <= Math.Max(0.05, MaxRelativeVolumeError(reference)) + 1e-12);
        Assert.All(cells, c => Assert.InRange(c.Lamellae.Count, 0, 8));
    }

    [Fact]
    public void SizePowerCountMatchesItsMean()
    {
        var cell = new Cell(1, [0.5, 0.5, 0.5], 0.1, 0, 2, 0.1, [0, 0, 1], 0.5, [0.0, 1.0]);
        var rng = new Tessa.Infra.Xoshiro256StarStar(3);
        // L / L_med = 2, n̄ = 2, a = 1: mean 4 (1 + Poisson(3)), cap far away.
        double mean = Enumerable.Range(0, 20000).Average(_ => DeterministicHelpers.SizePowerCount(cell, 100, 2, 1, 1, rng));
        Assert.Equal(4, mean, 0.05);
        // A small grain still gets one lamella.
        Assert.Equal(1, DeterministicHelpers.SizePowerCount(cell, 100, 1, 1, 100, rng));
        Assert.Equal(1, DeterministicHelpers.SizePowerCount(cell, 1, 5, 1, 1, rng));
    }

    // ── bands ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(SolverBackend.Deterministic)]
    [InlineData(SolverBackend.Annealing)]
    public void BandsKeepTheVolumeOfTheirLamella(SolverBackend backend)
    {
        var reference = FixtureCase.BaseConfig() with { SolverBackend = backend };
        var banded = reference with { Model = new ModelOptions { Lamellae = new LamellaOptions { BandCount = 4, BandGapRatio = 0.5 } } };
        var single = Run(reference);
        var bands = Run(banded);
        Assert.Contains(single, c => c.Lamellae.Count > 0);
        int squeezed = 0;
        for (int i = 0; i < single.Count; i++)
        {
            var (a, b) = (single[i], bands[i]);
            Assert.Equal(4 * a.Lamellae.Count, b.Lamellae.Count);
            if (a.Lamellae.Count == 0) continue;
            Assert.Equal(a.Lamellae.Sum(l => l.Volume), b.Lamellae.Sum(l => l.Volume), a.Volume * 1e-9);
            for (int j = 0; j < a.Lamellae.Count; j++)
            {
                var band = b.Lamellae.Skip(4 * j).Take(4).ToList();
                // Equal twins, centred on their lamella, evenly spaced.
                Assert.All(band, t => Assert.Equal(band[0].Width, t.Width, 15));
                Assert.Equal(a.Lamellae[j].Center, band.Average(t => t.Center), 1e-12);
                double gap = band[1].Center - band[0].Center - 2 * band[0].Width;
                Assert.True(gap > 0);
                Assert.True(gap <= 0.5 * 2 * band[0].Width * (1 + 1e-9));
                if (gap < 0.5 * 2 * band[0].Width * (1 - 1e-6)) squeezed++;
            }
            // Twins don't overlap and stay in the grain.
            var sorted = b.Lamellae.OrderBy(l => l.Center).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Center - sorted[k].Width > sorted[k - 1].Center + sorted[k - 1].Width);
            Assert.True(sorted[0].Center - sorted[0].Width > b.A && sorted[^1].Center + sorted[^1].Width < b.B);
        }
        Assert.True(squeezed < single.Sum(c => c.Lamellae.Count), "every band had to be squeezed");
    }

    [Fact]
    public void BandedGeometryIsWatertight()
    {
        var config = FixtureCase.BaseConfig() with { Model = new ModelOptions { Lamellae = new LamellaOptions { BandCount = 3 } } };
        var result = BuildGeometry(config);
        var r = result.Geometry.Report;
        Assert.True(r.IsWatertight);
        Assert.True(r.MaxSubCellVolumeError < 1e-13, $"{r.MaxSubCellVolumeError}");
        Assert.Equal(1.0, Enumerable.Range(0, result.Geometry.SubCells.Count).Sum(result.Geometry.Volume), 12);
    }

    // The exact nested geometry of the medium fixture after placement with the config's options.
    internal static Tessa.Runner.GeometryStage.Result BuildGeometry(AppConfig config, int seed = 42)
    {
        var withInputs = FixtureCase.Medium.WithInputs(config);
        var inputs = Tessa.Runner.Pipeline.ReadInputs(withInputs);
        var twinning = Tessa.Runner.Pipeline.AnalyzeTwinning(withInputs, inputs);
        var cells = Tessa.Runner.Pipeline.BuildCells(withInputs, inputs, twinning, Tessa.Runner.Pipeline.ComputeGeometry(withInputs, inputs, twinning));
        FixtureCase.Solve(withInputs, cells, seed);
        Tessa.Runner.Pipeline.ApplyLamellaModel(withInputs, inputs, cells, seed);
        var (layout, _) = Tessa.Runner.Pipeline.TwoScaleLayoutOf(withInputs, inputs, twinning, cells);
        return Tessa.Runner.GeometryStage.Build(inputs, twinning, layout);
    }

    // Placement and the lamella model steps after it, as the pipeline runs them.
    internal static (List<Cell> Cells, Tessa.Runner.SimulationInputs Inputs, System.Text.Json.Nodes.JsonObject? Summary) RunModel(AppConfig config, int seed = 42)
    {
        var withInputs = FixtureCase.Medium.WithInputs(config);
        var inputs = Tessa.Runner.Pipeline.ReadInputs(withInputs);
        var twinning = Tessa.Runner.Pipeline.AnalyzeTwinning(withInputs, inputs);
        var cells = Tessa.Runner.Pipeline.BuildCells(withInputs, inputs, twinning, Tessa.Runner.Pipeline.ComputeGeometry(withInputs, inputs, twinning));
        FixtureCase.Solve(withInputs, cells, seed);
        var summary = Tessa.Runner.Pipeline.ApplyLamellaModel(withInputs, inputs, cells, seed);
        return (cells, inputs, summary);
    }

    // ── terminations ─────────────────────────────────────────────────────────

    private static AppConfig Terminating(double share, TerminationCompensation compensation = TerminationCompensation.Widen) =>
        FixtureCase.BaseConfig() with
        {
            Model = new ModelOptions { Lamellae = new LamellaOptions { TerminationShare = share, TerminationCompensation = compensation } },
        };

    [Fact]
    public void TerminationsKeepTheTwinnedVolumeOfEveryGrain()
    {
        var (reference, inputs, none) = RunModel(FixtureCase.BaseConfig());
        Assert.Null(none);
        var (cells, _, summary) = RunModel(Terminating(0.5));
        var t = summary!["terminations"]!;
        int terminated = t["terminated"]!.GetValue<int>();
        Assert.True(terminated > 0 && terminated < t["lamellae"]!.GetValue<int>(), t.ToJsonString());
        Assert.Equal(0, t["grains_short_of_volume"]!.GetValue<int>());
        var indices = Enumerable.Range(0, cells.Count).Where(i => cells[i].Lamellae.Count > 0).ToList();
        var full = Tessa.Runner.Terminations.FullCells(inputs, indices);
        foreach (int i in indices)
        {
            // Same lamellae as the reference, ends only where terminated.
            Assert.Equal(reference[i].Lamellae.Count, cells[i].Lamellae.Count);
            double before = Tessa.Runner.Terminations.TwinnedVolume(full[i], reference[i]);
            double after = Tessa.Runner.Terminations.TwinnedVolume(full[i], cells[i]);
            Assert.True(after >= before * (1 - 1e-6), $"cell {i}: {after} < {before}");
            Assert.True(after <= before * (1 + 1e-6), $"cell {i}: {after} > {before}");
            foreach (var (l, j) in cells[i].Lamellae.Select((l, j) => (l, j)))
            {
                if (l.Termination is null)
                {
                    Assert.Equal(reference[i].Lamellae[j], l);
                    continue;
                }
                // The cut is in the lamella's plane, and the kept piece is part of the slab.
                Assert.Equal(0, Tessa.Geometry.Vec3.Dot(Tessa.Geometry.Vec3.From(l.Termination.Direction), Tessa.Geometry.Vec3.From(cells[i].TwinningNormal).Normalized()), 9);
                Assert.True(l.Width >= reference[i].Lamellae[j].Width - 1e-12);
                Assert.True(l.Volume > 0);
            }
        }
        // Reproducible from the seed.
        var (again, _, _) = RunModel(Terminating(0.5));
        Assert.Equal(cells.SelectMany(c => c.Lamellae.Select(l => (l.Center, l.Width, l.Termination?.Offset))),
            again.SelectMany(c => c.Lamellae.Select(l => (l.Center, l.Width, l.Termination?.Offset))));
    }

    [Fact]
    public void WithoutCompensationTerminationsLoseVolume()
    {
        var (reference, inputs, _) = RunModel(FixtureCase.BaseConfig());
        var (cells, _, summary) = RunModel(Terminating(1, TerminationCompensation.None));
        Assert.True(summary!["terminations"]!["grains_short_of_volume"]!.GetValue<int>() > 0);
        var indices = Enumerable.Range(0, cells.Count).Where(i => cells[i].Lamellae.Count > 0).ToList();
        var full = Tessa.Runner.Terminations.FullCells(inputs, indices);
        foreach (int i in indices)
        {
            Assert.All(cells[i].Lamellae.Zip(reference[i].Lamellae), p => Assert.Equal(p.Second.Width, p.First.Width));
            Assert.True(Tessa.Runner.Terminations.TwinnedVolume(full[i], cells[i]) < Tessa.Runner.Terminations.TwinnedVolume(full[i], reference[i]));
        }
    }

    [Fact]
    public void TerminatedGeometryIsWatertightAndSectionsShowEnds()
    {
        var result = BuildGeometry(Terminating(0.6));
        var geometry = result.Geometry;
        var r = geometry.Report;
        Assert.True(r.IsWatertight, $"open {r.OpenSubCells}, unpaired {r.UnpairedGrainFaces}");
        Assert.Equal(0, r.EmptySubCells);
        Assert.True(r.MaxSubCellVolumeError < 1e-12, $"{r.MaxSubCellVolumeError}");
        Assert.True(r.MaxGrainVolumeError < 1e-12, $"{r.MaxGrainVolumeError}");
        Assert.Equal(1.0, Enumerable.Range(0, geometry.SubCells.Count).Sum(geometry.Volume), 12);
        Assert.Contains(geometry.Grains, g => g.Splits is not null);
        Assert.Contains(geometry.SubCells, s => s.Piece == 1 && s.Family == 0 && geometry.Grains[s.Grain].SplitOf(s.Layer) is not null);

        var stats = Tessa.Runner.SectionStatistics.Compute(geometry, Tessa.Runner.SectionStatistics.RandomPlanes(8, seed: 5));
        var summary = Tessa.Runner.SectionStatistics.Summarize(stats);
        Assert.True(summary.TracesEndingInside > 0, $"{summary.TracesEndingInside}");
        var reference = Tessa.Runner.SectionStatistics.Summarize(
            Tessa.Runner.SectionStatistics.Compute(BuildGeometry(FixtureCase.BaseConfig()).Geometry, Tessa.Runner.SectionStatistics.RandomPlanes(8, seed: 5)));
        Assert.Equal(0, reference.TracesEndingInside);
    }

    internal static double MaxRelativeVolumeError(IEnumerable<Cell> cells) => cells
        .Where(c => c.Lamellae.Count > 0)
        .Select(c => Math.Abs(c.Lamellae.Sum(l => l.Volume) - c.Volume * c.VolumeFraction) / (c.Volume * c.VolumeFraction))
        .DefaultIfEmpty(0)
        .Max();

    // ── nucleation ───────────────────────────────────────────────────────────

    // Mean distance of the centres from the middle of their grain's Feret interval, in units
    // of its half-length.
    private static double MeanOffCentre(IEnumerable<Cell> cells) => cells
        .SelectMany(c => c.Lamellae.Select(l => Math.Abs(2 * (l.Center - c.A) / (c.B - c.A) - 1)))
        .Average();

    [Theory]
    [InlineData(LamellaNucleation.Boundary)]
    [InlineData(LamellaNucleation.TripleJunction)]
    public void NucleationSitesMoveTheLamellaeAndKeepTheVolume(LamellaNucleation nucleation)
    {
        var uniform = Run(ThinLamellae(new LamellaOptions()));
        var config = ThinLamellae(new LamellaOptions { Nucleation = nucleation });
        var cells = Run(config);
        Assert.Contains(cells, c => c.NucleationCdf is not null);
        Assert.All(cells.Where(c => c.NucleationCdf is not null), c =>
        {
            Assert.Equal(Tessa.Runner.NucleationSites.Bins, c.NucleationCdf!.Count);
            Assert.Equal(1, c.NucleationCdf[^1]);
            Assert.True(c.NucleationCdf.Zip(c.NucleationCdf.Skip(1)).All(p => p.First <= p.Second));
        });
        // The solver meets the volume as well as with uniform positions.
        double tolerance = Math.Max(0.05, MaxRelativeVolumeError(uniform)) + 1e-12;
        Assert.True(MaxRelativeVolumeError(cells) <= tolerance, $"{MaxRelativeVolumeError(cells)}");
        foreach (var c in cells.Where(c => c.Lamellae.Count > 1))
        {
            var sorted = c.Lamellae.OrderBy(l => l.Center).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Center - sorted[k].Width > sorted[k - 1].Center + sorted[k - 1].Width);
        }
        // Boundary sites don't move the lamellae off the centre of the Feret interval on average:
        // over seeds 1–10 MeanOffCentre(boundary) − MeanOffCentre(uniform) lies in [−0.045, 0.003]
        // (mean −0.012), and in [−0.018, 0.013] (mean −0.001) with the original volume reading.
        // So it isn't asserted.
        Assert.NotEqual(uniform.SelectMany(c => c.Lamellae.Select(l => l.Center)), cells.SelectMany(c => c.Lamellae.Select(l => l.Center)));
        Assert.Equal(FixtureCase.ToSnapshot(cells).ToJsonString(), FixtureCase.ToSnapshot(Run(config)).ToJsonString());
        // Packets start at nucleation sites too.
        var clustered = Run(ThinLamellae(new LamellaOptions { Nucleation = nucleation, Spacing = LamellaSpacing.Clustered, ClusterSpread = 0.05 }));
        Assert.True(MaxRelativeVolumeError(clustered) <= tolerance);
    }

    // ── two twin families ────────────────────────────────────────────────────

    private static AppConfig TwoFamilies(double probability, double share = 0.3) => FixtureCase.BaseConfig() with
    {
        Model = new ModelOptions { Lamellae = new LamellaOptions { SecondFamilyProbability = probability, SecondFamilyShare = share } },
    };

    [Fact]
    public void ASecondFamilyTakesItsShareOfTheTwinnedVolume()
    {
        var (reference, inputs, _) = RunModel(FixtureCase.BaseConfig());
        var (cells, _, summary) = RunModel(TwoFamilies(1));
        var f = summary!["second_family"]!;
        Assert.True(f["grains_with_second_family"]!.GetValue<int>() > 0, f.ToJsonString());
        var indices = Enumerable.Range(0, cells.Count).Where(i => cells[i].Lamellae.Count > 0).ToList();
        var full = Tessa.Runner.Terminations.FullCells(inputs, indices);
        int withShare = 0;
        foreach (int i in indices)
        {
            var family = cells[i].SecondFamily;
            if (family is null) continue;
            Assert.Equal(reference[i].Lamellae.Count, family.Lamellae.Count);
            Assert.True(Math.Abs(Tessa.Geometry.Vec3.Dot(Tessa.Geometry.Vec3.From(family.Normal).Normalized(),
                Tessa.Geometry.Vec3.From(cells[i].TwinningNormal).Normalized())) < 0.999);
            double before = Tessa.Runner.Terminations.TwinnedVolume(full[i], reference[i]);
            double first = Tessa.Runner.Terminations.TwinnedVolume(full[i], cells[i]);
            double second = Tessa.Runner.SecondFamilies.Volume(full[i], cells[i]);
            Assert.Equal(before, first + second, before * 1e-6);
            Assert.Equal(second, family.Lamellae.Sum(l => l.Volume), before * 1e-9);
            if (Math.Abs(second / before - 0.3) < 1e-6) withShare++;
            // The first family thinned in place; the second family's slabs are disjoint.
            Assert.All(cells[i].Lamellae.Zip(reference[i].Lamellae), p =>
            {
                Assert.Equal(p.Second.Center, p.First.Center);
                Assert.True(p.First.Width <= p.Second.Width);
            });
            var sorted = family.Lamellae.OrderBy(l => l.Center).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Center - sorted[k].Width > sorted[k - 1].Center + sorted[k - 1].Width);
        }
        Assert.True(withShare > 0);
        // Reproducible from the seed; probability 0 is the reference.
        var (again, _, _) = RunModel(TwoFamilies(1));
        Assert.Equal(cells.SelectMany(c => c.SecondFamily?.Lamellae ?? []), again.SelectMany(c => c.SecondFamily?.Lamellae ?? []));
        Assert.Null(RunModel(TwoFamilies(0)).Summary);
    }

    [Fact]
    public void TwoFamilyGeometryIsWatertightAndSectionsShowBothFamilies()
    {
        var geometry = BuildGeometry(TwoFamilies(1)).Geometry;
        var r = geometry.Report;
        Assert.True(r.IsWatertight, $"open {r.OpenSubCells}, unpaired {r.UnpairedGrainFaces}");
        Assert.Equal(0, r.EmptySubCells);
        Assert.True(r.MaxSubCellVolumeError < 1e-12, $"{r.MaxSubCellVolumeError}");
        Assert.True(r.MaxGrainVolumeError < 1e-12, $"{r.MaxGrainVolumeError}");
        Assert.Equal(1.0, Enumerable.Range(0, geometry.SubCells.Count).Sum(geometry.Volume), 12);
        Assert.Contains(geometry.SubCells, s => s.Family == 2 && s.IsLamella && s.Normal is not null);

        var planes = Tessa.Runner.SectionStatistics.RandomPlanes(8, seed: 5);
        var summary = Tessa.Runner.SectionStatistics.Summarize(Tessa.Runner.SectionStatistics.Compute(geometry, planes));
        Assert.True(summary.TwoFamilyShare > 0, $"{summary.TwoFamilyShare}");
        var reference = Tessa.Runner.SectionStatistics.Summarize(
            Tessa.Runner.SectionStatistics.Compute(BuildGeometry(FixtureCase.BaseConfig()).Geometry, planes));
        Assert.Equal(0, reference.TwoFamilyShare);
    }

    // ── continuation across boundaries ───────────────────────────────────────

    [Fact]
    public void ContinuedLamellaeMeetTheirNeighboursAndKeepTheVolume()
    {
        var (reference, _, _) = RunModel(FixtureCase.BaseConfig());
        var config = FixtureCase.BaseConfig() with
        {
            Model = new ModelOptions { Lamellae = new LamellaOptions { ContinuationProbability = 1, ContinuationMaxDisorientation = 62.8 } },
        };
        var (cells, _, summary) = RunModel(config);
        var c = summary!["continuation"]!;
        int continued = c["continued"]!.GetValue<int>();
        Assert.True(continued > 0, c.ToJsonString());
        Assert.Equal(c["drawn"]!.GetValue<int>(), continued + c["rejected"]!.GetValue<int>());
        int moved = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            Assert.Equal(reference[i].Lamellae.Count, cells[i].Lamellae.Count);
            if (cells[i].Lamellae.SequenceEqual(reference[i].Lamellae)) continue;
            moved++;
            // The same twinned volume (the solver's measure), the hard core kept.
            Assert.Equal(reference[i].Lamellae.Sum(l => l.Volume), cells[i].Lamellae.Sum(l => l.Volume), 1e-9);
            var sorted = cells[i].Lamellae.OrderBy(l => l.Center).ToList();
            for (int k = 1; k < sorted.Count; k++)
                Assert.True(sorted[k].Center - sorted[k].Width >= sorted[k - 1].Center + sorted[k - 1].Width + cells[i].MinDistanceAmongLamellae - 1e-12);
            Assert.True(sorted[0].Center - sorted[0].Width >= cells[i].A + cells[i].MinDistanceFromEndpoints - 1e-12);
            Assert.True(sorted[^1].Center + sorted[^1].Width <= cells[i].B - cells[i].MinDistanceFromEndpoints + 1e-12);
        }
        Assert.Equal(continued, moved);
        // A small cutoff allows fewer boundaries.
        var strict = config with { Model = new ModelOptions { Lamellae = new LamellaOptions { ContinuationProbability = 1, ContinuationMaxDisorientation = 20 } } };
        Assert.True(RunModel(strict).Summary!["continuation"]!["eligible_boundaries"]!.GetValue<int>() < c["eligible_boundaries"]!.GetValue<int>());
    }
}
