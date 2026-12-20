using System.IO.Compression;
using System.Text;

namespace Tessa.Studies;

// A study's meshed runs as one zip for FEM: per run the Abaqus mesh, the sub-cell table and
// the records that say how it was made; Gmsh's intermediate files are left out.
//
//   <study>/README.txt
//   <study>/study.json, study_manifest.json, study.csv, summary.csv, summary.md
//   <study>/runs/<id>/run.json, results.json, fraction_check.csv
//   <study>/runs/<id>/mesh/2scale.inp, subcells.csv, mesh_quality.json
//   <study>/runs/<id>/geometry/nested.tess, subcells.csv
public static class StudyPackage
{
    public sealed record Outcome(string ZipPath, int Runs, long Bytes);

    // Files of a finished, meshed run, relative to its folder → their path in the zip.
    private static readonly (string Source, string Target)[] RunFiles =
    [
        ("run.json", "run.json"),
        ("artifacts/results.json", "results.json"),
        ("artifacts/fraction_check.csv", "fraction_check.csv"),
        ("artifacts/mesh/2scale.inp", "mesh/2scale.inp"),
        ("artifacts/mesh/subcells.csv", "mesh/subcells.csv"),
        ("artifacts/mesh/mesh_quality.json", "mesh/mesh_quality.json"),
        ("artifacts/geometry/nested.tess", "geometry/nested.tess"),
        ("artifacts/geometry/subcells.csv", "geometry/subcells.csv"),
    ];

    // Runs that can't go into the package (not done, or not meshed), with the reason.
    public static IReadOnlyList<(PlannedRun Run, string Reason)> Missing(StudyPlan plan)
    {
        var d = plan.Definition;
        var missing = new List<(PlannedRun, string)>();
        foreach (var run in plan.Runs)
        {
            var dir = StudyRunner.RunDirectory(d, run);
            if (StudyRunner.StateOf(d, run) != StudyRunState.Done) missing.Add((run, "not run"));
            else if (!File.Exists(Path.Combine(dir, "artifacts", "mesh", "2scale.inp"))) missing.Add((run, "not meshed"));
        }
        return missing;
    }

    // Writes the zip. Every planned run must be done and meshed (see Missing), unless
    // finishedOnly packs just those that are.
    public static Outcome Write(StudyPlan plan, string zipPath, bool finishedOnly = false)
    {
        var d = plan.Definition;
        var missing = Missing(plan);
        if (missing.Count > 0 && !finishedOnly)
            throw new StudyException(
                $"{missing.Count} of {plan.Runs.Count} runs can't be packaged: " +
                string.Join(", ", missing.Take(5).Select(m => $"{m.Run.Id} ({m.Reason})")) +
                (missing.Count > 5 ? ", …" : "") +
                $"; run the study and mesh its runs first (tessa mesh {Path.Combine(StudyRunner.RunsDirectory(d), "*")}).");
        var skip = missing.Select(m => m.Run.Id).ToHashSet(StringComparer.Ordinal);
        var runs = plan.Runs.Where(r => !skip.Contains(r.Id)).ToList();
        if (runs.Count == 0) throw new StudyException("No run is done and meshed yet.");

        StudySummary.Write(plan);
        zipPath = Path.GetFullPath(zipPath);
        Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
        var temp = zipPath + ".tmp";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            string root = d.Name;
            void Add(string source, string entry) =>
                zip.CreateEntryFromFile(source, $"{root}/{entry}", CompressionLevel.Optimal);

            var readme = zip.CreateEntry($"{root}/README.txt");
            using (var writer = new StreamWriter(readme.Open(), new UTF8Encoding(false)))
                writer.Write(Readme(plan, runs.Count, missing));
            foreach (var file in new[] { "study.json", StudyRunner.ManifestFile, StudySummary.RunsCsv, StudySummary.SummaryCsv, StudySummary.SummaryMd })
                if (File.Exists(Path.Combine(d.Directory, file))) Add(Path.Combine(d.Directory, file), file);
            foreach (var run in runs)
            {
                var dir = StudyRunner.RunDirectory(d, run);
                foreach (var (source, target) in RunFiles)
                {
                    var path = Path.Combine(dir, source);
                    if (File.Exists(path)) Add(path, $"runs/{run.Id}/{target}");
                }
            }
        }
        File.Move(temp, zipPath, overwrite: true);
        return new Outcome(zipPath, runs.Count, new FileInfo(zipPath).Length);
    }

    private static string Readme(StudyPlan plan, int runs, IReadOnlyList<(PlannedRun Run, string Reason)> missing)
    {
        var d = plan.Definition;
        var sb = new StringBuilder();
        sb.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"Study {d.Name}: {runs} runs ({plan.PointCount} grid points × {d.Realizations} realizations, study seed {plan.Seed}).\n");
        sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"Made with Tessa {StudyRunner.TessaVersion}.\n\n");
        if (missing.Count > 0)
            sb.Append(System.Globalization.CultureInfo.InvariantCulture,
                    $"INCOMPLETE: {missing.Count} of {plan.Runs.Count} planned runs are missing: ")
                .AppendJoin(", ", missing.Select(m => $"{m.Run.Id} ({m.Reason})")).Append(".\n\n");
        sb.Append("""
            Each run in runs/<id>/ (the id lists the grid values and the realization):

              mesh/2scale.inp         Abaqus input for the Mentat import: 10-node tetrahedra (C3D10),
                                      one element set poly<N> per sub-cell (sub-cell N of
                                      geometry/subcells.csv), the cube's node sets and surfaces
              mesh/subcells.csv       per sub-cell: grain, phase (matrix or lamella), orientation,
                                      exact volume, mesh volume, elements, worst dihedral angle
              mesh/mesh_quality.json  element counts and quality (smallest dihedral angles)
              geometry/nested.tess    the exact nested tessellation (Neper .tess format)
              geometry/subcells.csv   the sub-cells of the exact geometry
              results.json            grains and their lamellae (the solver's result)
              fraction_check.csv      twinned volume fraction per grain: target vs exact geometry
              run.json                configuration, seed, versions and checks of the run

            study.csv has one row per run (grid values, realization, seed, twinned volume
            fraction, …); summary.md gives the means, SDs and 95% confidence intervals per grid
            point. See docs/06-studies.md and docs/05-meshing.md in the Tessa repository.

            """);
        return sb.ToString();
    }
}
