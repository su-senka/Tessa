using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Runner;

namespace Tessa.Desktop.Tests;

public sealed class ViewModelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-desktop-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string TinyConfig => Path.Combine(Headless.RepoRoot, "examples", "tiny", "config.json");

    private static ConfigField Field(ConfigEditorViewModel editor, string key) =>
        editor.Sections.SelectMany(s => s.Fields).Single(f => f.Key == key);

    [Fact]
    public void ShortcutsBecomeCtrlOffTheMac()
    {
        PlatformUi.OverrideIsMac = false;
        try
        {
            Assert.Equal("Stop the run (Ctrl+.)", PlatformUi.Text("Stop the run (⌘.)"));
            Assert.Equal("Ctrl+Shift+E", PlatformUi.Text("⇧⌘E"));
            Assert.Equal("Inspector (Ctrl+Alt+I)", PlatformUi.Text("Inspector (⌥⌘I)"));
            Assert.Equal("Sidebar (Ctrl+Alt+S)", PlatformUi.Text("Sidebar (⌃⌘S)"));
            Assert.Equal("Show in " + PlatformUi.FileManager + " (Ctrl+Shift+R)", PlatformUi.Text("Show in Finder (⇧⌘R)"));
            var g = (string text) => PlatformUi.Gesture(Avalonia.Input.KeyGesture.Parse(text)).ToString();
            Assert.Equal(Avalonia.Input.KeyGesture.Parse("Ctrl+R").ToString(), g("Cmd+R"));
            Assert.Equal(Avalonia.Input.KeyGesture.Parse("Ctrl+Shift+S").ToString(), g("Shift+Cmd+S"));
            Assert.Equal(Avalonia.Input.KeyGesture.Parse("Ctrl+Alt+S").ToString(), g("Ctrl+Cmd+S"));
            Assert.Equal(Avalonia.Input.KeyGesture.Parse("F11").ToString(), g("Ctrl+Cmd+F"));
        }
        finally
        {
            PlatformUi.OverrideIsMac = null;
        }
        if (OperatingSystem.IsMacOS())
            Assert.Equal("Stop the run (⌘.)", PlatformUi.Text("Stop the run (⌘.)"));
    }

    // A study edited, saved, run and summarized through its page.
    [Fact]
    public async Task StudyPageEditsRunsAndSummarizes()
    {
        var file = Path.Combine(_dir, "study", "study.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $$"""{ "base_config": "{{TinyConfig.Replace("\\", "\\\\")}}", "realizations": 2, "grid": {}, "description": "kept" }""");

        using var study = new StudyViewModel(file);
        Assert.True(study.IsValid);
        Assert.Equal(StudyTab.Runs, study.SelectedTab);
        Assert.Equal("1 grid point × 2 realizations = 2 runs", study.PlanText);
        Assert.Contains("kappa", study.KnownKeys);
        Assert.Contains("model.neper_regularization", study.KnownKeys);

        // Editing: a bad value is reported, a good one plans the grid.
        study.AddGridRowCommand.Execute(null);
        Assert.Equal("macroscopic_strain", study.GridRows[0].Key);
        Assert.False(study.IsValid); // no values yet
        study.GridRows[0].Values = "0.1, 0.2";
        study.AddGridRowCommand.Execute(null);
        study.GridRows[1].Values = "0, 20";
        Assert.True(study.IsDirty);
        Assert.True(study.IsValid);
        Assert.Equal("4 grid points × 2 realizations = 8 runs", study.PlanText);
        study.Realizations = "x";
        Assert.Contains("realizations", study.DefinitionErrors);
        study.Realizations = "2";
        study.Seed = "9";
        study.Save();
        Assert.False(study.IsDirty);
        var saved = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("kept", saved["description"]!.GetValue<string>());
        Assert.Equal("[0.1,0.2]", saved["grid"]!["macroscopic_strain"]!.ToJsonString());
        Assert.Equal(4, study.Matrix.Count);
        Assert.Equal("eps = 0.1, kappa = 0", study.Matrix[0].Label);

        await study.RunAsync();
        Assert.Null(study.Error);
        Assert.Equal(8, study.DoneCount);
        Assert.All(study.Matrix.SelectMany(r => r.Cells), c => Assert.True(c.IsDone));
        Assert.Equal(StudyTab.Results, study.SelectedTab);
        Assert.Equal("Continue", study.RunButtonText);

        // Results in the paper's layout: ε down, κ across.
        Assert.True(study.HasResults);
        Assert.Equal(2, study.ResultRows.Count);
        Assert.Equal(["kappa = 0", "kappa = 20"], study.Layout!.ColumnLabels);
        Assert.Matches(@"^0\.\d{4} \(0\.\d{4}\)$", study.ResultRows[0].Cells[0].Mean);
        study.SelectedMetric = 2;
        Assert.Matches(@"^\d\.\d{3} ", study.ResultRows[0].Cells[0].Mean);

        // A finished run opens; study.csv goes to Regression.
        string? opened = null;
        study.OpenRunRequested += (_, dir) => opened = dir;
        study.OpenRunCommand.Execute(study.Matrix[1].Cells[0]);
        Assert.EndsWith("eps-0p1_kappa-20_r01", opened);
        string? csv = null;
        study.RegressionRequested += (_, path) => csv = path;
        study.OpenInRegressionCommand.Execute(null);
        Assert.Equal(Path.Combine(study.Directory, "study.csv"), csv);

        // Reopened, the page shows the finished study.
        using var again = new StudyViewModel(file);
        Assert.Equal(StudyTab.Results, again.SelectedTab);
        Assert.Equal(8, again.DoneCount);
    }

    [Theory]
    [InlineData("0.1, 0.2", "[0.1,0.2]")]
    [InlineData("[0,0,1], [1,1,0]", "[[0,0,1],[1,1,0]]")]
    [InlineData("per-grain, single", "[\"per-grain\",\"single\"]")]
    [InlineData("true, false", "[true,false]")]
    [InlineData("", "[]")]
    public void GridValuesParse(string text, string json)
    {
        Assert.Equal(json, StudyGridRow.Parse(text).ToJsonString());
        Assert.Equal(json, StudyGridRow.Parse(StudyGridRow.Format(StudyGridRow.Parse(text))).ToJsonString());
    }

    [Fact]
    public void EditorLoadsAndValidatesTheExampleConfig()
    {
        var editor = new ConfigEditorViewModel();
        editor.Load(TinyConfig);

        Assert.True(editor.IsValid);
        Assert.Equal("0.2", Field(editor, "macroscopic_strain").Text);
        Assert.Equal("deterministic", Field(editor, "solver_backend").SelectedChoice!.Value);
        Assert.Equal("1, 1.2, 1.2, 1, 1", Field(editor, "growth_rates").Text);
        Assert.Equal("./inputs/tessellation", Field(editor, "tessellation_path").Text);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void InvalidInputIsReportedOnItsField()
    {
        var editor = new ConfigEditorViewModel();
        editor.Load(TinyConfig);

        Field(editor, "macroscopic_strain").Text = "abc";
        Assert.False(editor.IsValid);
        Assert.Equal("Expected number, got string.", Field(editor, "macroscopic_strain").Error);

        Field(editor, "macroscopic_strain").Text = "0.15";
        Field(editor, "max_lamellae_per_cell").Text = "6";
        Assert.Null(Field(editor, "macroscopic_strain").Error);
        Assert.StartsWith("Needs at least max_lamellae_per_cell (6) values", Field(editor, "growth_rates").Error);

        Field(editor, "max_lamellae_per_cell").Text = "3";
        Assert.True(editor.IsValid);
        Assert.True(editor.IsDirty);
        Assert.Equal(0.15, editor.Config!.MacroscopicStrain);
    }

    [Fact]
    public void SavingKeepsRelativePathsAndWritesModelOptions()
    {
        var editor = new ConfigEditorViewModel();
        editor.Load(TinyConfig);
        Field(editor, "model.canonical_normal_sign").IsChecked = true;
        var streams = Field(editor, "model.random_streams");
        Assert.Equal("shared", streams.SelectedChoice!.Value);
        streams.SelectedChoice = streams.Choices.Single(c => c.Value == "per-grain");

        var copy = Path.Combine(Headless.RepoRoot, "examples", "tiny", $"edited-{Guid.NewGuid():N}.json");
        try
        {
            editor.Save(copy);
            var json = JsonNode.Parse(File.ReadAllText(copy))!;
            Assert.Equal("./inputs/tessellation", json["tessellation_path"]!.GetValue<string>());
            Assert.True(json["model"]!["canonical_normal_sign"]!.GetValue<bool>());
            Assert.True(ConfigLoader.LoadConfig(copy).Model.CanonicalNormalSign);
            Assert.Equal(RandomStreams.PerGrain, ConfigLoader.LoadConfig(copy).Model.RandomStreams);
            Assert.False(editor.IsDirty);
        }
        finally
        {
            File.Delete(copy);
        }
    }

    [Fact]
    public void LibraryFindsRunsWithTheirManifest()
    {
        var config = ConfigLoader.LoadConfig(TinyConfig) with { TargetPath = _dir, Seed = 42 };
        SimulationRunner.RunSimulation(config, runIdOverride: "found", runNeper: false);

        var run = Assert.Single(RunLibrary.Discover([_dir]));
        Assert.Equal("found", run.Name);
        Assert.Equal(5, run.Cells);
        Assert.Equal(6, run.Lamellae);
        Assert.Equal(0.2, run.MacroscopicStrain);
        Assert.True(run.IsReferenceModel);
    }

    [Fact]
    public async Task RunningFromTheShellOpensTheNewRun()
    {
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        using var shell = new MainWindowViewModel(settings);
        shell.NewRun.Open(TinyConfig);
        Field(shell.NewRun.Editor, "target_path").Text = _dir;
        Field(shell.NewRun.Editor, "run_id").Text = "from-shell";
        shell.NewRun.RunNeper = false;
        Assert.True(shell.RunCommand.CanExecute(null));

        await shell.RunCommand.ExecuteAsync(null);

        Assert.Null(shell.RunError);
        Assert.False(shell.IsRunning);
        var page = Assert.IsType<RunDetailViewModel>(shell.CurrentPage);
        Assert.Equal("from-shell", page.Title);
        Assert.Equal("5", page.Tiles[0].Value);
        Assert.Equal(7, page.Stages.Count);
        Assert.Contains(_dir, settings.Current.ResultFolders);
    }

    [Fact]
    public void RerunLoadsTheRunsConfigurationWithItsSeed()
    {
        var config = ConfigLoader.LoadConfig(TinyConfig) with { TargetPath = _dir, Seed = null };
        var result = SimulationRunner.RunSimulation(config, runIdOverride: "random-seed", runNeper: false);

        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        settings.AddResultFolder(_dir);
        using var shell = new MainWindowViewModel(settings);
        shell.OpenRun(shell.History.AllRuns.Single(r => r.Name == "random-seed").Run);
        Assert.Equal(RunMode.Analyze, shell.Mode);
        Assert.True(shell.ShowRunAgainButton);
        shell.RerunCurrentCommand.Execute(null);

        Assert.Same(shell.NewRun, shell.CurrentPage);
        Assert.Equal(RunMode.Setup, shell.Mode);
        Assert.Null(shell.SelectedItem); // the run is still in context: Analyze goes back to it
        Assert.True(shell.CanAnalyze);
        Assert.True(shell.NewRun.Editor.IsValid);
        Assert.Equal(result.Seed, shell.NewRun.Editor.Config!.Seed);
        Assert.False(shell.NewRun.Editor.HasFile);
    }

    [Fact]
    public async Task GeneratedGrainStructureFeedsTheNewRun()
    {
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        using var shell = new MainWindowViewModel(settings);
        shell.NewRun.Open(TinyConfig);
        var tool = shell.GrainStructure;
        tool.Intensity = "20";
        tool.Seed = "3";
        tool.OutputFolder = Path.Combine(_dir, "inputs");

        await tool.GenerateCommand.ExecuteAsync(null);

        Assert.Null(tool.Error);
        var grains = Assert.IsType<Tessa.Microstructure.GrainStructure>(tool.Result);
        Assert.Equal(grains.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), tool.Tiles[0].Value);
        Assert.True(File.Exists(tool.Written!.Manifest));

        // Generating again into the same folder asks before replacing the inputs.
        await tool.GenerateCommand.ExecuteAsync(null);
        Assert.True(tool.ConfirmReplace);
        await tool.ReplaceCommand.ExecuteAsync(null);
        Assert.False(tool.ConfirmReplace);
        Assert.Null(tool.Error);

        shell.UseGeneratedInputsCommand.Execute(null);
        Assert.Same(shell.NewRun, shell.CurrentPage);
        Assert.Equal(tool.Written.Tessellation, Field(shell.NewRun.Editor, "tessellation_path").Text);
        Assert.True(shell.NewRun.Editor.IsValid);
        Assert.Equal(tool.Written.Orientations, shell.NewRun.Editor.Config!.OrientationSamplePath);
    }

    // The Section tab cuts the run's nested geometry and links its selection to the table.
    [Fact]
    public async Task SectionCutsTheGeometryAndSelectsGrains()
    {
        var fixture = Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "medium");
        var config = ConfigLoader.LoadConfig(TinyConfig) with
        {
            TessellationPath = Path.Combine(fixture, "tessellation"),
            OrientationSamplePath = Path.Combine(fixture, "orientations"),
            InnerCellsPath = Path.Combine(fixture, "inner_cells"),
            TargetPath = _dir,
            Seed = 42,
        };
        SimulationRunner.RunSimulation(config, runIdOverride: "section", runNeper: false);
        var summary = RunLibrary.Discover([_dir]).Single();
        var run = new RunDetailViewModel(summary);

        run.SelectedTab = RunTab.Section;
        var section = run.Section;
        Assert.True(section.HasGeometry);
        Assert.NotEmpty(section.Shapes);
        Assert.Contains(section.Shapes, s => s.IsLamella);
        Assert.Equal(4, section.Outline.Length);

        // Moving the plane changes the section; an oblique plane gives a non-square outline.
        var before = section.Shapes;
        section.Position = 0.2;
        Assert.Equal("z = 0.200", section.PlaneText);
        Assert.NotEqual(before.Select(s => s.SubCell), section.Shapes.Select(s => s.SubCell));
        section.Axis = SectionAxis.Oblique;
        Assert.Equal(3, section.Outline.Length); // near the origin corner: a triangle

        // Section → table and table → section.
        int cid = section.Shapes[0].Cid;
        section.SelectedCid = cid;
        Assert.Equal(cid, run.SelectedGrain?.Grain);
        var other = run.Grains.First(g => g.Grain != cid);
        run.SelectedGrain = other;
        Assert.Equal(other.Grain, section.SelectedCid);

        // The selected grain's details.
        Assert.Equal(other.Grain.ToString(System.Globalization.CultureInfo.InvariantCulture), section.SelectedRows[0].Value);

        // Filters dim, not hide.
        section.Axis = SectionAxis.Z;
        section.Position = 0.5;
        section.TwinnedOnly = true;
        Assert.Contains(section.Shapes, s => s.Dimmed);
        Assert.Contains(section.Shapes, s => !s.Dimmed);

        // Export EBSD Map…: the plane on screen, as .ctf (from the extension) with its ground truth.
        Assert.Equal("section-ebsd-z-0.50.ang", section.EbsdName);
        var written = await section.ExportEbsdAsync(Path.Combine(_dir, "map.ctf"));
        Assert.Equal([Path.Combine(_dir, "map.ctf"), Path.Combine(_dir, "map-truth.csv")], written);
        var ctf = File.ReadAllLines(written[0]);
        Assert.Contains("XCells\t400", ctf);
        Assert.Equal(400 * 400 + 1, File.ReadLines(written[1]).Count());
    }

    private static string NeperFixture(string name) =>
        Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "neper", name + ".tess");

    // Any Neper .tess file opens on its own: 3D with orientations in any descriptor, 2D,
    // multiscale and non-cube domains.
    [Fact]
    public void TessellationFilesShowAnyNeperTessellation()
    {
        var cube = new TessellationViewModel(NeperFixture("cube-rodrigues"));
        var section = cube.Section;
        Assert.True(section.HasGeometry);
        Assert.False(section.IsRun);
        Assert.True(section.HasOrientations);
        Assert.Null(section.SymmetryNote); // cubic
        Assert.Equal(SectionColoring.Orientation, section.Coloring);
        Assert.Equal("3D · 12 cells", cube.Subtitle);
        Assert.Equal("3D · 12 cells", TessellationViewModel.Describe(NeperFixture("cube-rodrigues")));
        Assert.NotEmpty(section.Shapes);
        Assert.Equal(4, section.Outline.Length);
        Assert.Equal("z = 0.500", section.PlaneText);
        // Orientation colours differ between cells (not all the zero-orientation colour).
        Assert.True(section.Shapes.Select(sh => sh.Fill).Distinct().Count() > 1);
        int cid = section.Shapes[0].Cid;
        section.SelectedCid = cid;
        Assert.Equal(cid.ToString(System.Globalization.CultureInfo.InvariantCulture), section.SelectedRows[0].Value);
        Assert.Contains(section.SelectedRows, r => r.Label == "Volume");
        Assert.Contains(section.SelectedRows, r => r.Label == "Euler (Bunge)");
        section.Mode = SectionMode.ThreeD;
        Assert.NotEmpty(section.SceneTriangles);
        Assert.Equal(System.Numerics.Vector3.One, section.SceneBoxMax);

        // Neper writes random triclinic orientations by default: the colours say they are cubic.
        var square = new TessellationViewModel(NeperFixture("square-2d")).Section;
        Assert.True(square.Is2D);
        Assert.True(square.HasOrientations);
        Assert.Contains("triclinic", square.SymmetryNote);
        Assert.Equal(10, square.Shapes.Count);
        Assert.Equal(4, square.Outline.Length);

        // Without orientations: coloured by cell.
        var lines = File.ReadAllLines(NeperFixture("square-2d")).ToList();
        int ori = lines.FindIndex(l => l.Trim() == "*ori");
        lines.RemoveRange(ori, 12); // *ori, the descriptor, 10 rows
        var plain = Path.Combine(_dir, "plain-2d.tess");
        File.WriteAllLines(plain, lines);
        var unoriented = new TessellationViewModel(plain).Section;
        Assert.False(unoriented.HasOrientations);
        Assert.Equal(SectionColoring.Grain, unoriented.Coloring);
        Assert.Equal(10, unoriented.Shapes.Count);

        var multiscale = new TessellationViewModel(NeperFixture("multiscale")).Section;
        Assert.True(multiscale.IsMultiscale);
        multiscale.Coloring = SectionColoring.Parent;
        multiscale.SelectedCid = multiscale.Shapes[0].Cid;
        Assert.Contains(multiscale.SelectedRows, r => r.Label == "Scale ids");

        // A cylinder: the plane moves through its height and the outline is its section.
        var cylinder = new TessellationViewModel(NeperFixture("cylinder")).Section;
        Assert.True(cylinder.Outline.Length > 8);
        cylinder.Axis = SectionAxis.X;
        Assert.StartsWith("x = ", cylinder.PlaneText);
        Assert.NotEmpty(cylinder.Shapes);

        var broken = Path.Combine(_dir, "broken.tess");
        File.WriteAllText(broken, "***tess\n **format\n   3.5\n***end\n");
        var bad = new TessellationViewModel(broken);
        Assert.False(bad.Section.HasGeometry);
        Assert.Contains("broken.tess", bad.Section.Message);
    }

    // Clicking a header sorts by it (again: reversed), within the filter, keeping the selection.
    [Fact]
    public void GrainsSortByColumnAndKeepTheSelection()
    {
        var run = MediumRun("sorting");
        Assert.Equal(run.Grains.Select(g => g.Grain).Order(), run.Grains.Select(g => g.Grain));
        var volume = run.GrainColumns.Single(c => c.Title == "Volume");
        run.SelectedGrain = run.Grains[3];
        var selected = run.SelectedGrain;

        run.SortGrainsCommand.Execute(volume);
        Assert.Equal(System.ComponentModel.ListSortDirection.Ascending, volume.Direction);
        Assert.Equal("Volume ▲", volume.Text);
        Assert.Equal(run.Grains.Select(g => g.Volume).Order(), run.Grains.Select(g => g.Volume));
        Assert.Null(run.GrainColumns[0].Direction);
        Assert.Same(selected, run.SelectedGrain);

        run.SortGrainsCommand.Execute(volume);
        Assert.Equal(run.Grains.Select(g => g.Volume).OrderDescending(), run.Grains.Select(g => g.Volume));

        run.TwinnedOnly = true;
        Assert.All(run.Grains, g => Assert.True(g.Twinned));
        Assert.Equal(run.Grains.Select(g => g.Volume).OrderDescending(), run.Grains.Select(g => g.Volume));
    }

    private RunDetailViewModel MediumRun(string name)
    {
        var fixture = Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "medium");
        var config = ConfigLoader.LoadConfig(TinyConfig) with
        {
            TessellationPath = Path.Combine(fixture, "tessellation"),
            OrientationSamplePath = Path.Combine(fixture, "orientations"),
            InnerCellsPath = Path.Combine(fixture, "inner_cells"),
            TargetPath = _dir,
            Seed = 42,
        };
        SimulationRunner.RunSimulation(config, runIdOverride: name, runNeper: false);
        return new RunDetailViewModel(RunLibrary.Discover([_dir]).Single(r => r.Name == name));
    }

    // 3D: the block cut at the plane, exploded, isolated, and picking.
    [Fact]
    public void ThreeDSceneCutsExplodesAndPicks()
    {
        var run = MediumRun("scene");
        run.SelectedTab = RunTab.Section;
        var section = run.Section;
        section.Mode = SectionMode.ThreeD;
        Assert.NotEmpty(section.SceneTriangles);

        // Uncut, the block's surface: the six cube faces. Cut at z = 0.5 the top half goes
        // and the view keeps its fit.
        section.CutAtPlane = false;
        int whole = section.SceneTriangles.Count;
        Assert.All(section.SceneTriangles, t => Assert.True(OnCubeFace(t.A) && OnCubeFace(t.B) && OnCubeFace(t.C)));
        section.CutAtPlane = true;
        Assert.All(section.SceneTriangles, t => Assert.True(t.A.Z <= 0.5f + 1e-6f && t.B.Z <= 0.5f + 1e-6f && t.C.Z <= 0.5f + 1e-6f));
        Assert.Equal(System.Numerics.Vector3.One, section.FitMax - section.FitMin);

        // Exploding shows the faces between cells and grows the view.
        section.Explode = 0.5;
        Assert.True(section.SceneTriangles.Count > whole);
        Assert.True((section.FitMax - section.FitMin).X > 1.2f);
        section.Explode = 0;

        // Picking selects the grain (and the Grains row); only that grain can be shown.
        int item = section.SceneTriangles[0].Item;
        section.PickCommand.Execute(item);
        int cid = section.SelectedCid!.Value;
        Assert.Equal(cid, run.SelectedGrain?.Grain);
        Assert.Contains(section.SceneHighlight!, h => h);
        section.SelectedOnly = true;
        Assert.NotEmpty(section.SceneTriangles);
        var items = section.SceneTriangles.Select(t => t.Item).Distinct().ToList();
        Assert.All(items, i => Assert.True(section.SceneHighlight![i]));
        Assert.False(section.SceneShowsCube);
        section.PickCommand.Execute(-1);
        Assert.Null(section.SelectedCid);
    }

    private static bool OnCubeFace(System.Numerics.Vector3 p)
    {
        static bool Wall(float v) => Math.Abs(v) < 1e-5f || Math.Abs(v - 1) < 1e-5f;
        return Wall(p.X) || Wall(p.Y) || Wall(p.Z);
    }

    // 3D with the run's mesh: the elements of 2scale.inp, after Tessa removed Gmsh's slivers
    // (needs Gmsh; skipped without it).
    [Fact]
    public async Task ThreeDShowsTheDeliveredMeshAndItsQuality()
    {
        var gmshPath = Tessa.Meshing.GmshExecutable.Discover();
        if (gmshPath is null) return;
        var run = MediumRun("meshed");
        var quality = MeshStage.MeshRun(run.Summary.WorkspaceDir, new Tessa.Meshing.MeshSizing(),
            new Tessa.Meshing.GmshRunner(gmshPath), new Tessa.Meshing.ImproveOptions());
        run = new RunDetailViewModel(run.Summary);
        run.SelectedTab = RunTab.Section;
        var section = run.Section;
        section.Mode = SectionMode.ThreeD;
        Assert.True(section.HasMesh);
        Assert.False(section.ShowsMeshOptions);
        int geometry = section.SceneTriangles.Count;

        section.ShowMesh = true;
        for (int i = 0; i < 600 && section.IsLoadingMesh; i++) await Task.Delay(50);
        Assert.False(section.IsLoadingMesh);
        Assert.True(section.ShowsMeshOptions);
        Assert.True(section.SceneTriangles.Count > 5 * geometry);
        Assert.All(section.SceneTriangles, t => Assert.Equal(7, t.Edges));
        Assert.All(section.SceneTriangles, t => Assert.True(t.Tag >= 0));
        // The improved mesh, not Gmsh's: the same smallest angle as mesh_quality.json.
        double min = quality["min_dihedral_degrees"]!.GetValue<double>();
        Assert.Contains(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"smallest dihedral {min:0.00}°"), section.MeshStats);
        Assert.StartsWith(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{quality["elements"]!.GetValue<int>():N0} elements"), section.MeshStats);

        // Quality colours.
        section.Coloring = SectionColoring.ElementQuality;
        var palette = section.SceneTriangles.Select(t => t.Color).Distinct().ToList();
        Assert.True(palette.Count > 10);
        Assert.Equal(SectionLegend.Quality, section.Legend);

        // Only the worst elements: anywhere in the cube, each marked. The threshold is the first
        // histogram edge with elements below it.
        int worst = 0;
        foreach (var bin in quality["min_dihedral_histogram"]!.AsArray())
        {
            worst += bin!["elements"]!.GetValue<int>();
            section.WorstThreshold = bin["to"]!.GetValue<double>();
            if (worst > 0) break;
        }
        section.WorstOnly = true;
        // Only the surface of the kept elements is drawn, so one enclosed by other worst
        // elements shows no face of its own; its marker still shows it.
        Assert.InRange(section.SceneTriangles.Select(t => t.Tag).Distinct().Count(), 1, worst);
        Assert.Equal(worst <= 300 ? worst : 0, section.SceneMarkers.Count);

        // Many worst elements: no markers.
        section.WorstThreshold = 30;
        Assert.Empty(section.SceneMarkers);

        // Without the cut, the mesh's surface is the cube's.
        section.WorstOnly = false;
        section.CutAtPlane = false;
        Assert.All(section.SceneTriangles, t => Assert.True(OnCubeFace(t.A) && OnCubeFace(t.B) && OnCubeFace(t.C)));

        // Leaving the mesh ends its options.
        section.ShowMesh = false;
        Assert.Equal(SectionColoring.Orientation, section.Coloring);
        Assert.False(section.ShowsMeshOptions);
    }

    [Fact]
    public void QualityColoursFollowTheStops()
    {
        Assert.Equal(SectionViewModel.QualityStops[0].Color, SectionViewModel.QualityColor(0));
        Assert.Equal(SectionViewModel.QualityStops[2].Color, SectionViewModel.QualityColor(10));
        Assert.Equal(SectionViewModel.QualityStops[^1].Color, SectionViewModel.QualityColor(65));
        var mid = SectionViewModel.QualityColor(7.5);
        Assert.InRange(mid.G, SectionViewModel.QualityStops[1].Color.G, SectionViewModel.QualityStops[2].Color.G);
    }
}

public sealed class SoftwareRendererTests
{
    private static Tessa.Desktop.Rendering.SceneTriangle[] Quad(float x, int item) =>
    [
        new(new(x, 0, 0), new(x, 1, 0), new(x, 1, 1), 0xFF808080, item, 3),
        new(new(x, 0, 0), new(x, 1, 1), new(x, 0, 1), 0xFF808080, item, 6),
    ];

    [Fact]
    public void NearerTrianglesWinAndBackFacesAreCulled()
    {
        var renderer = new Tessa.Desktop.Rendering.SoftwareRenderer();
        var camera = new Tessa.Desktop.Rendering.OrbitCamera(0, 0, 1); // looking along −x
        var centre = new System.Numerics.Vector3(0.5f, 0.5f, 0.5f);

        renderer.Render([.. Quad(0.2f, 1), .. Quad(0.8f, 2)], camera, centre, 1, 100, 100, 1);
        Assert.Equal(2, renderer.ItemAt(50, 50));
        Assert.Equal(-1, renderer.TagAt(50, 50));
        Assert.Equal(-1, renderer.ItemAt(1, 1));
        Assert.Equal(0, renderer.Pixels[0]); // transparent where nothing is drawn
        Assert.NotEqual(0, renderer.Pixels[50 * 100 + 50]);

        // Seen from behind (−x side), both quads face away.
        renderer.Render([.. Quad(0.2f, 1), .. Quad(0.8f, 2)], camera with { Azimuth = 180 }, centre, 1, 100, 100, 1);
        Assert.Equal(-1, renderer.ItemAt(50, 50));
    }

    [Fact]
    public void OnlyPolygonEdgesAreDrawn()
    {
        var renderer = new Tessa.Desktop.Rendering.SoftwareRenderer();
        renderer.Render(Quad(0.5f, 0), new(0, 0, 1), new(0.5f, 0.5f, 0.5f), 1, 200, 200, 1);
        int fill = renderer.Pixels[100 * 200 + 120];
        // The diagonal of the quad (y = z) is not an edge; its outline is.
        Assert.Equal(fill, renderer.Pixels[100 * 200 + 100]);
        int left = Enumerable.Range(0, 200).First(x => renderer.Items[100 * 200 + x] == 0);
        Assert.NotEqual(fill, renderer.Pixels[100 * 200 + left]);
    }

    [Fact]
    public void TagsAndPanAreApplied()
    {
        var renderer = new Tessa.Desktop.Rendering.SoftwareRenderer();
        Tessa.Desktop.Rendering.SceneTriangle[] quad =
        [
            new(new(0.5f, 0, 0), new(0.5f, 1, 0), new(0.5f, 1, 1), 0xFF808080, 0, 0, 41),
            new(new(0.5f, 0, 0), new(0.5f, 1, 1), new(0.5f, 0, 1), 0xFF808080, 0, 0, 42),
        ];
        var centre = new System.Numerics.Vector3(0.5f, 0.5f, 0.5f);
        var camera = new Tessa.Desktop.Rendering.OrbitCamera(0, 0, 1);
        renderer.Render(quad, camera, centre, 1, 100, 100, 1);
        Assert.Equal(41, renderer.TagAt(70, 60)); // right of the diagonal, below it
        Assert.Equal(42, renderer.TagAt(30, 40));

        // Panning right by the quad's half width moves its left edge to the centre.
        renderer.Render(quad, camera with { PanX = 0.5 }, centre, 1, 100, 100, 1);
        Assert.Equal(-1, renderer.ItemAt(48, 50));
        Assert.Equal(0, renderer.ItemAt(52, 50));
        var p = (camera with { PanX = 0.5 }).Project(new(0.5f, 0, 0.5f), centre, 1, 100, 100);
        Assert.Equal(50, p.X, 3);
    }
}

// Removing runs, studies and tessellations from History.
public sealed class HistoryRemovalTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-history-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string TinyConfig => Path.Combine(Headless.RepoRoot, "examples", "tiny", "config.json");


    private sealed class AnswerDialogs(bool confirm) : IDialogs
    {
        public int Asked { get; private set; }
        public Task<string?> OpenFileAsync(string title, IReadOnlyList<string>? patterns = null) => Task.FromResult<string?>(null);
        public Task<string?> SaveFileAsync(string title, string suggestedName, IReadOnlyList<string>? patterns = null) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
        {
            Asked++;
            return Task.FromResult(confirm);
        }
    }

    private SettingsStore SettingsWithRun(string runId)
    {
        var config = ConfigLoader.LoadConfig(TinyConfig) with { TargetPath = _dir, Seed = 1 };
        SimulationRunner.RunSimulation(config, runIdOverride: runId, runNeper: false);
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        settings.AddResultFolder(_dir);
        // New Run would otherwise open the repo's example, and History would list whatever
        // runs are in examples/tiny/result on this machine.
        settings.Update(s => s with { LastConfigPath = ConfigIn(_dir) });
        return settings;
    }

    // The tiny example's config, written into dir with absolute paths and dir as its target.
    private static string ConfigIn(string dir)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(TinyConfig))!.AsObject();
        var example = Path.GetDirectoryName(TinyConfig)!;
        foreach (var key in json.Select(p => p.Key).Where(k => k.EndsWith("_path", StringComparison.Ordinal)).ToList())
            json[key] = Path.GetFullPath(Path.Combine(example, (string)json[key]!));
        json["target_path"] = dir;
        var file = Path.Combine(dir, "config.json");
        File.WriteAllText(file, json.ToJsonString());
        return file;
    }

    private static HistoryRun? Row(MainWindowViewModel shell, string name) => shell.History.AllRuns.SingleOrDefault(r => r.Name == name);

    [Fact]
    public void RemovingARunHidesItUntilShownAgain()
    {
        var settings = SettingsWithRun("to-hide");
        using var shell = new MainWindowViewModel(settings);
        var row = Row(shell, "to-hide")!;
        Assert.Equal("1", shell.HistoryItem.Badge);
        Assert.False(shell.ShowHiddenRunsCommand.CanExecute(null));
        shell.OpenRun(row.Run);

        shell.RemoveFromHistory(row);

        Assert.Null(Row(shell, "to-hide"));
        Assert.Same(shell.History, shell.CurrentPage);
        Assert.Same(shell.HistoryItem, shell.SelectedItem);
        Assert.Null(shell.HistoryItem.Badge);
        Assert.True(Directory.Exists(row.Run.WorkspaceDir)); // the files stay
        // Still hidden after a restart.
        using (var again = new MainWindowViewModel(new SettingsStore(Path.Combine(_dir, "settings.json"))))
            Assert.Null(Row(again, "to-hide"));

        Assert.True(shell.ShowHiddenRunsCommand.CanExecute(null));
        shell.ShowHiddenRunsCommand.Execute(null);
        Assert.NotNull(Row(shell, "to-hide"));
        Assert.Empty(settings.Current.HiddenRuns);
    }

    [Fact]
    public void TheMenuBarHidesTheRunShown()
    {
        var settings = SettingsWithRun("shown");
        using var shell = new MainWindowViewModel(settings);
        Assert.False(shell.HideCurrentRunCommand.CanExecute(null));
        shell.OpenRun(Row(shell, "shown")!.Run);
        Assert.True(shell.HideCurrentRunCommand.CanExecute(null));

        shell.HideCurrentRunCommand.Execute(null);

        Assert.Null(Row(shell, "shown"));
        Assert.Same(shell.History, shell.CurrentPage);
        Assert.False(shell.CanAnalyze);
    }

    [Fact]
    public async Task MovingARunToTheTrashAsksFirst()
    {
        var settings = SettingsWithRun("keep");
        using var shell = new MainWindowViewModel(settings);
        var dialogs = new AnswerDialogs(confirm: false);
        shell.Dialogs = dialogs;
        var run = Row(shell, "keep")!.Run;

        await shell.MoveRunToTrashAsync(run);

        Assert.Equal(1, dialogs.Asked);
        Assert.True(Directory.Exists(run.WorkspaceDir));
        Assert.NotNull(Row(shell, "keep"));
    }

    [Fact]
    public void RemovingAStudyKeepsItsFiles()
    {
        var studyFile = Path.Combine(_dir, "study", "study.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyFile)!);
        File.WriteAllText(studyFile, $$"""{ "base_config": "{{TinyConfig.Replace("\\", "/")}}", "realizations": 1, "grid": {} }""");
        var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
        using var shell = new MainWindowViewModel(settings);
        shell.OpenStudy(studyFile);
        Assert.IsType<StudyViewModel>(shell.CurrentPage);
        var study = Assert.Single(shell.History.Studies);

        shell.RemoveFromHistory(study);

        Assert.Empty(shell.History.Studies);
        Assert.Empty(settings.Current.StudyFiles);
        Assert.True(File.Exists(studyFile));
        Assert.Same(shell.History, shell.CurrentPage);
    }

    // History lists runs of their own and a study's runs; filters, search, Compare with two
    // selected; a run opens in Analyze and its modes move between its pages.
    [Fact]
    public void HistoryFiltersOpensAndCompares()
    {
        var settings = SettingsWithRun("own");
        var studyFile = Path.Combine(_dir, "study", "study.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyFile)!);
        File.WriteAllText(studyFile, $$"""{ "base_config": "{{TinyConfig.Replace("\\", "/")}}", "realizations": 1, "seed": 2, "grid": {} }""");
        Tessa.Studies.StudyRunner.Run(Tessa.Studies.StudyRunner.Plan(Tessa.Studies.StudyDefinition.Load(studyFile)));
        settings.AddStudy(studyFile);
        using var shell = new MainWindowViewModel(settings);
        var history = shell.History;

        Assert.Equal(2, history.AllRuns.Count);
        Assert.Equal("2", shell.HistoryItem.Badge);
        history.Filter = HistoryFilter.Studies;
        Assert.Equal("study", Assert.Single(history.Runs).Study);
        history.Filter = HistoryFilter.Runs;
        Assert.Equal("own", Assert.Single(history.Runs).Name);
        history.Filter = HistoryFilter.Today;
        Assert.Equal(2, history.Runs.Count);
        history.Filter = HistoryFilter.Warnings;
        Assert.Empty(history.Runs);
        history.Filter = HistoryFilter.All;
        history.Search = "own";
        Assert.Single(history.Runs);
        history.Search = "";

        Assert.False(history.CompareSelectedCommand.CanExecute(null));
        history.Selected = history.Runs.ToList();
        history.CompareSelectedCommand.Execute(null);
        Assert.Same(shell.Compare, shell.CurrentPage);
        Assert.Equal(history.Runs[0].Run.WorkspaceDir, shell.Compare.Left!.WorkspaceDir);
        Assert.Equal(history.Runs[1].Run.WorkspaceDir, shell.Compare.Right!.WorkspaceDir);

        history.OpenCommand.Execute(history.Runs.Single(r => r.Name == "own"));
        Assert.Equal(RunMode.Analyze, shell.Mode);
        Assert.True(shell.ShowModes);
        shell.Mode = RunMode.Run;
        Assert.Same(shell.RunPage, shell.CurrentPage);
        Assert.True(shell.RunPage.ShowsRecord);
        shell.Mode = RunMode.Setup;
        Assert.Same(shell.NewRun, shell.CurrentPage);
        Assert.Equal(1, shell.NewRun.Editor.Config!.Seed);
        shell.Mode = RunMode.Analyze;
        Assert.Equal("own", Assert.IsType<RunDetailViewModel>(shell.CurrentPage).Title);
        // New Run from the sidebar starts afresh.
        shell.SelectedItem = shell.NewRunItem;
        Assert.False(shell.CanAnalyze);
        Assert.Same(shell.NewRunItem, shell.SelectedTool);
        shell.SelectedItem = shell.HistoryItem;
        Assert.Null(shell.SelectedTool);
        Assert.Same(shell.HistoryItem, shell.SelectedFooter);
    }

    [Fact]
    public void TheFreedesktopTrashKeepsWhereItCameFrom()
    {
        if (OperatingSystem.IsWindows()) return; // the freedesktop Trash is Linux-only, and Windows paths get percent-encoded
        var data = Path.Combine(_dir, "xdg");
        foreach (var round in new[] { "", ".2" })
        {
            var run = Path.Combine(_dir, "results", "run 1");
            Directory.CreateDirectory(run);
            File.WriteAllText(Path.Combine(run, "results.json"), "{}");

            Trash.MoveFreedesktop(run, data);

            Assert.False(Directory.Exists(run));
            Assert.True(File.Exists(Path.Combine(data, "Trash", "files", "run 1" + round, "results.json")));
            var info = File.ReadAllText(Path.Combine(data, "Trash", "info", "run 1" + round + ".trashinfo"));
            Assert.StartsWith("[Trash Info]\nPath=" + Path.GetFullPath(run).Replace(" ", "%20"), info);
            Assert.Contains("DeletionDate=", info);
        }
    }

    // The system's own Trash (macOS, Windows): only with TESSA_TRASH_TEST=1, as it leaves a
    // small "tessa-trash-test-…" folder in the Trash.
    [Fact]
    public void MovesAFolderToTheSystemTrash()
    {
        if (Environment.GetEnvironmentVariable("TESSA_TRASH_TEST") != "1" || OperatingSystem.IsLinux()) return;
        var folder = Path.Combine(_dir, $"tessa-trash-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "note.txt"), "Moved here by Tessa's tests; safe to delete.");

        Trash.Move(folder);

        Assert.False(Directory.Exists(folder));
        Assert.Throws<FileNotFoundException>(() => Trash.Move(folder));
    }
}
