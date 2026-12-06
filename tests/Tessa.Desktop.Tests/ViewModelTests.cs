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
        Assert.Equal(7, run.Lamellae);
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
        shell.SelectedItem = shell.SidebarItems.OfType<SidebarItem>().Single(i => i.Run?.Name == "random-seed");
        shell.RerunCurrentCommand.Execute(null);

        Assert.Same(shell.NewRun, shell.CurrentPage);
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
    public void SectionCutsTheGeometryAndSelectsGrains()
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
    }
}
