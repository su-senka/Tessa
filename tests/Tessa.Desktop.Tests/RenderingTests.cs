using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Desktop.Views;
using Tessa.Runner;

namespace Tessa.Desktop.Tests;

// Renders every page in both appearances (catches binding and layout errors). Set
// TESSA_SCREENSHOTS=<dir> to also save the frames as PNG for review; TESSA_SCREENSHOT_LANGUAGE=cs
// renders them in Czech.
[Collection("Headless")]
public sealed class RenderingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-render-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Tessa's accent (its dictionary in the accent contract) reaches the app's tokens and
    // Fluent's own controls in both appearances.
    [Fact]
    public async Task TheAccentReachesTokensAndFluent()
    {
        await Headless.Run(() =>
        {
            var app = Application.Current!;
            string Accent(ThemeVariant variant) =>
                app.TryGetResource("AccentBrush", variant, out var brush) ? ((Avalonia.Media.ISolidColorBrush)brush!).Color.ToString() : "";
            var fluent = app.Styles.OfType<Avalonia.Themes.Fluent.FluentTheme>().Single();
            Assert.Equal("#ff2f5bea", Accent(ThemeVariant.Light));
            Assert.Equal("#ff2f5bea", Accent(ThemeVariant.Dark));
            Assert.Equal(Avalonia.Media.Color.Parse("#2F5BEA"), fluent.Palettes[ThemeVariant.Dark].Accent);
            Assert.All(Tessa.Design.Theme.DesignTheme.AccentKeys, key => Assert.True(app.TryGetResource(key, ThemeVariant.Light, out _)));
        });
    }

    // Live numbers (.num) take Inter's tabular figures: "111" is as wide as "000".
    [Fact]
    public async Task LiveNumbersUseTabularFigures()
    {
        await Headless.Run(() =>
        {
            double Width(string text, bool num)
            {
                var block = new TextBlock { Text = text, FontSize = 13 };
                if (num) block.Classes.Add("num");
                var window = new Window { Content = block };
                window.Show();
                block.Measure(Size.Infinity);
                window.Close();
                return block.DesiredSize.Width;
            }
            Assert.Equal(Width("000", num: true), Width("111", num: true), 3);
            Assert.NotEqual(Width("000", num: false), Width("111", num: false), 3);
        });
    }

    // Settings ▸ Appearance: Dark (the default), Light or the system's, applied at once.
    [Fact]
    public async Task AppearanceIsDarkByDefaultAndAppliesAtOnce()
    {
        Assert.Equal(Tessa.Design.Theme.AppAppearance.Dark, new AppSettings().Appearance);
        await Headless.Run(() =>
        {
            var app = Application.Current!;
            var before = app.RequestedThemeVariant;
            var settings = new SettingsStore(Path.Combine(_dir, "appearance.json"));
            using var main = new MainWindowViewModel(settings);
            var vm = new SettingsViewModel(settings, main);
            try
            {
                vm.Appearance = Tessa.Design.Theme.AppAppearance.Light;
                Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);
                vm.Appearance = Tessa.Design.Theme.AppAppearance.System;
                Assert.Equal(ThemeVariant.Default, app.RequestedThemeVariant);
                Assert.Equal(Tessa.Design.Theme.AppAppearance.System, new SettingsStore(Path.Combine(_dir, "appearance.json")).Current.Appearance);
            }
            finally
            {
                app.RequestedThemeVariant = before;
            }
        });
    }

    // The article's Figs 5–8 from a study, as the app draws them; 2× doubles the pixels.
    [Fact]
    public void PaperFiguresDrawFromAStudy()
    {
        var studyFile = Path.Combine(_dir, "figures", "study.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyFile)!);
        File.WriteAllText(studyFile, new System.Text.Json.Nodes.JsonObject
        {
            ["base_config"] = Path.Combine(Headless.RepoRoot, "examples", "tiny", "config.json"),
            ["realizations"] = 2,
            ["seed"] = 3,
            ["grid"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "kappa": [0, 20], "macroscopic_strain": [0.1, 0.2] }"""),
        }.ToJsonString());
        var plan = Tessa.Studies.StudyRunner.Plan(Tessa.Studies.StudyDefinition.Load(studyFile));
        Tessa.Studies.StudyRunner.Run(plan);
        foreach (var kind in Enum.GetValues<Tessa.Plotting.StudyFigures.Kind>())
        {
            var paths = Tessa.Plotting.StudyFigures.Draw(plan, kind, Path.Combine(_dir, "figures", $"k{(int)kind}"));
            Assert.All(paths, p => Assert.True(new FileInfo(p).Length > 1000));
            if (kind != Tessa.Plotting.StudyFigures.Kind.LamellaPositions) Assert.Single(paths);
        }
        int Width(string p) { using var s = SkiaSharp.SKCodec.Create(p); return s.Info.Width; }
        var one = Tessa.Plotting.StudyFigures.Draw(plan, Tessa.Plotting.StudyFigures.Kind.LamellaCounts, Path.Combine(_dir, "figures", "one"))[0];
        string two;
        using (Tessa.Plotting.Figures.Scaled(2))
            two = Tessa.Plotting.StudyFigures.Draw(plan, Tessa.Plotting.StudyFigures.Kind.LamellaCounts, Path.Combine(_dir, "figures", "two"))[0];
        Assert.Equal(2 * Width(one), Width(two));
    }

    [Fact]
    public async Task EveryPageRendersInLightAndDark()
    {
        // A run to show: the 125-grain regression fixture.
        var fixture = Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "medium");
        var config = ConfigLoader.LoadConfig(Path.Combine(Headless.RepoRoot, "examples", "tiny", "config.json")) with
        {
            TessellationPath = Path.Combine(fixture, "tessellation"),
            OrientationSamplePath = Path.Combine(fixture, "orientations"),
            InnerCellsPath = Path.Combine(fixture, "inner_cells"),
            TargetPath = _dir,
            Seed = 42,
        };
        SimulationRunner.RunSimulation(config, runIdOverride: "medium-42", runNeper: false);
        // A second run to compare with: another seed and the variant coupling (prototype).
        SimulationRunner.RunSimulation(config with
        {
            Seed = 43,
            Model = config.Model with { NeighbourCoupling = NeighbourCouplingKind.Variants, NeighbourCouplingStrength = 3, NeighbourCouplingSweeps = 2 },
        }, runIdOverride: "medium-43", runNeper: false);
        // Its mesh, when Gmsh is installed (for the 3D mesh view).
        var gmshPath = Tessa.Meshing.GmshExecutable.Discover();
        if (gmshPath is not null)
            MeshStage.MeshRun(RunLibrary.Discover([_dir]).Single(r => r.Name == "medium-42").WorkspaceDir, new Tessa.Meshing.MeshSizing(), new Tessa.Meshing.GmshRunner(gmshPath));

        // A study to show: κ × ε on the tiny example, six realizations (enough for box plots).
        var studyFile = Path.Combine(_dir, "study", "study.json");
        Directory.CreateDirectory(Path.GetDirectoryName(studyFile)!);
        File.WriteAllText(studyFile, new System.Text.Json.Nodes.JsonObject
        {
            ["base_config"] = Path.Combine(Headless.RepoRoot, "examples", "tiny", "config.json"),
            ["realizations"] = 6,
            ["seed"] = 5,
            ["grid"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "kappa": [0, 20], "macroscopic_strain": [0.1, 0.15, 0.2] }"""),
        }.ToJsonString());
        Tessa.Studies.StudyRunner.Run(Tessa.Studies.StudyRunner.Plan(Tessa.Studies.StudyDefinition.Load(studyFile)));

        // A grain structure to show (generated off the UI thread, before the window exists).
        var grains = Tessa.Microstructure.PglTessellation.Generate(new Tessa.Microstructure.PglParameters(), seed: 1);

        var screenshots = Environment.GetEnvironmentVariable("TESSA_SCREENSHOTS");
        if (Environment.GetEnvironmentVariable("TESSA_SCREENSHOT_LANGUAGE") is { Length: > 0 } language)
        {
            Tessa.Desktop.Localization.Translations.Install();
            Tessa.Design.Localization.L.Use(language);
        }
        int frames = 0;

        await Headless.Run(() =>
        {
            var settings = new SettingsStore(Path.Combine(_dir, "settings.json"));
            settings.AddResultFolder(_dir);
            settings.AddStudy(studyFile);
            using var vm = new MainWindowViewModel(settings);
            // TESSA_SCREENSHOT_HEIGHT: a taller window to review content below the fold.
            double height = double.TryParse(Environment.GetEnvironmentVariable("TESSA_SCREENSHOT_HEIGHT"), out var h) ? h : 820;
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = height };
            window.Show();

            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = variant;
                string mode = variant == ThemeVariant.Dark ? "dark" : "light";

                void Capture(string name)
                {
                    Dispatcher.UIThread.RunJobs();
                    var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frames++;
                    if (screenshots is not null)
                    {
                        Directory.CreateDirectory(screenshots);
                        SavePng(frame!, Path.Combine(screenshots, $"{name}-{mode}.png"));
                    }
                }

                vm.SelectedItem = vm.NewRunItem;
                Capture("new-run");

                vm.SelectedItem = vm.HistoryItem;
                Capture("history");

                vm.OpenRun(vm.History.AllRuns.Single(r => r.Name == "medium-42").Run);
                var run = Assert.IsType<RunDetailViewModel>(vm.CurrentPage);
                foreach (var tab in Enum.GetValues<RunTab>())
                {
                    run.SelectedTab = tab;
                    Capture($"run-{tab.ToString().ToLowerInvariant()}");
                }
                foreach (var tab in Enum.GetValues<DetailsTab>())
                {
                    run.ShowDetails(tab);
                    Capture($"run-{tab.ToString().ToLowerInvariant()}");
                }
                // The popover's file buttons reach the run's commands.
                var details = window.GetVisualDescendants().OfType<Popup>().Single(p => p.IsOpen).Child!;
                run.DetailsTab = DetailsTab.Files;
                Dispatcher.UIThread.RunJobs();
                var fileButtons = details.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.CommandParameter is OutputFile).ToList();
                Assert.NotEmpty(fileButtons);
                Assert.All(fileButtons, b => Assert.NotNull(b.Command));
                run.DetailsOpen = false;
                vm.Mode = RunMode.Run;
                Capture("run-mode");
                vm.Mode = RunMode.Analyze;
                // Sorting by clicking the real column headers (their bindings reach the view model).
                run.SelectedTab = RunTab.Grains;
                Dispatcher.UIThread.RunJobs();
                Button Header(string title) => window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.Classes.Contains("sortHeader") && b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().First().Text == Tessa.Design.Localization.L.T(title));
                Header("Propensity").Command!.Execute(Header("Propensity").CommandParameter);
                Header("Propensity").Command!.Execute(Header("Propensity").CommandParameter);
                Assert.Equal(run.Grains.Max(g => g.Propensity), run.Grains[0].Propensity);
                Assert.Equal("▼", Header("Propensity").GetVisualDescendants().OfType<TextBlock>().Last().Text);
                Capture("run-grains-sorted");
                Header("Grain").Command!.Execute(Header("Grain").CommandParameter);
                Assert.Equal(run.Grains.Min(g => g.Grain), run.Grains[0].Grain);

                run.SelectedTab = RunTab.Section;
                run.Section.Mode = SectionMode.Section;
                run.Section.Axis = SectionAxis.Oblique;
                run.Section.Coloring = SectionColoring.FractionError;
                run.Section.SelectedCid = run.Section.Shapes[0].Cid;
                Capture("run-section-oblique");
                run.Section.Axis = SectionAxis.Z;
                run.Section.Coloring = SectionColoring.Orientation;
                run.Section.SelectedCid = null;
                run.Section.Mode = SectionMode.ThreeD;
                Capture("run-3d");
                run.Section.Coloring = SectionColoring.Phase;
                run.Section.TwinnedOnly = true;
                run.Section.Explode = 0.6;
                run.Section.CutAtPlane = false;
                Capture("run-3d-exploded");
                run.Section.SelectedCid = run.Section.Shapes.First(sh => sh.IsLamella).Cid;
                run.Section.SelectedOnly = true;
                Capture("run-3d-grain");
                if (gmshPath is not null)
                {
                    run.Section.SelectedOnly = false;
                    run.Section.TwinnedOnly = false;
                    run.Section.Explode = 0;
                    run.Section.CutAtPlane = true;
                    run.Section.Coloring = SectionColoring.Orientation;
                    run.Section.ShowMesh = true;
                    for (int i = 0; i < 600 && run.Section.IsLoadingMesh; i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        Thread.Sleep(20);
                    }
                    Capture("run-3d-mesh");
                    run.Section.Coloring = SectionColoring.ElementQuality;
                    run.Section.WorstThreshold = 10;
                    run.Section.WorstOnly = true;
                    Capture("run-3d-mesh-worst");
                    run.Section.WorstOnly = false;
                    run.Section.ShowMesh = false;
                }
                run.Section.Mode = SectionMode.Section;
                run.Section.Coloring = SectionColoring.Orientation;
                run.Section.TwinnedOnly = false;
                run.Section.Explode = 0;
                run.Section.CutAtPlane = true;
                run.Section.SelectedOnly = false;
                run.Section.SelectedCid = null;

                vm.GrainStructure.OutputFolder = Path.Combine(_dir, "inputs");
                vm.GrainStructure.Result = grains;
                vm.SelectedItem = vm.GrainStructureItem;
                Capture("grain-structure");

                vm.SelectedItem = vm.OrientationsItem;
                Capture("orientations");

                vm.OpenStudy(studyFile);
                var study = Assert.IsType<StudyViewModel>(vm.CurrentPage);
                foreach (var tab in Enum.GetValues<StudyTab>())
                {
                    study.SelectedTab = tab;
                    Capture($"study-{tab.ToString().ToLowerInvariant()}");
                }
                // The results page scrolled down to the distribution chart.
                var results = window.GetVisualDescendants().OfType<ScrollViewer>()
                    .First(s => s.IsEffectivelyVisible && s.GetVisualDescendants().OfType<ContentControl>().Any(c => c.Name == "DistributionHost"));
                results.ScrollToEnd();
                Capture("study-distribution");
                results.ScrollToHome();
                // Neper tessellation files: a 3D cube with orientations (section and 3D) and a 2D one.
                var neper = Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "neper");
                vm.OpenTessellation(Path.Combine(neper, "cube-rodrigues.tess"));
                var tessellation = Assert.IsType<TessellationViewModel>(vm.CurrentPage);
                tessellation.Section.Mode = SectionMode.Section;
                Capture("tessellation-section");
                tessellation.Section.Mode = SectionMode.ThreeD;
                Capture("tessellation-3d");
                vm.OpenTessellation(Path.Combine(neper, "square-2d.tess"));
                Assert.IsType<TessellationViewModel>(vm.CurrentPage);
                Capture("tessellation-2d");

                // Compare Runs: the two runs (as History sends them), their differences, both
                // sections and both 3D views.
                vm.CompareRuns(vm.History.AllRuns.Single(r => r.Name == "medium-42").Run, vm.History.AllRuns.Single(r => r.Name == "medium-43").Run);
                Assert.Same(vm.CompareItem, vm.SelectedItem);
                var compare = Assert.IsType<CompareViewModel>(vm.CurrentPage);
                Assert.True(compare.HasBoth);
                Assert.Contains(compare.Settings, r => r.Label == "model.neighbour_coupling");
                Assert.Contains(compare.Results, r => r.Differs);
                Capture("compare");
                compare.LeftSection!.Mode = SectionMode.ThreeD;
                compare.LeftSection.Position = 0.3;
                Assert.Equal((SectionMode.ThreeD, 0.3), (compare.RightSection!.Mode, compare.RightSection.Position));
                Capture("compare-3d");
                // Save Image: the 3D view at 2× has twice the pixels of the view.
                var area = window.GetVisualDescendants().OfType<Grid>().First(g => g.Name == "ViewArea" && g.IsEffectivelyVisible);
                var png = Path.Combine(_dir, $"compare-3d-{mode}.png");
                ImageExport.SaveControl(area, png, 2);
                using (var saved = new Avalonia.Media.Imaging.Bitmap(png))
                    Assert.Equal((int)Math.Ceiling(area.Bounds.Width * 2), saved.PixelSize.Width);
                compare.LeftSection.Mode = SectionMode.Section;

                vm.Regression.DataPath = Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "stats", "synthetic.csv");
                vm.Regression.CompareFormula = "TSED ~ 0 + epsilon + I(epsilon^2)";
                vm.Regression.FitCommand.Execute(null);
                vm.SelectedItem = vm.RegressionItem;
                Capture("regression");

                vm.SidebarVisible = false;
                vm.InspectorVisible = false;
                vm.SelectedItem = vm.NewRunItem;
                Capture("new-run-collapsed");
                vm.SidebarVisible = true;
                vm.InspectorVisible = true;
            }

            var settingsWindow = new SettingsWindow { DataContext = new SettingsViewModel(settings, vm) };
            settingsWindow.Show();
            Dispatcher.UIThread.RunJobs();
            var settingsFrame = settingsWindow.CaptureRenderedFrame();
            if (screenshots is not null) SavePng(settingsFrame!, Path.Combine(screenshots, "settings-dark.png"));
            settingsWindow.Close();
            window.Close();

            // The Windows/Linux layout: menu in the window, normal title bar, Ctrl shortcuts.
            PlatformUi.OverrideIsMac = false;
            try
            {
                Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
                var framed = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
                framed.Show();
                Assert.True(framed.FindControl<NativeMenuBar>("MenuBar")!.IsVisible);
                vm.OpenStudy(studyFile);
                Dispatcher.UIThread.RunJobs();
                var frame = framed.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frames++;
                if (screenshots is not null) SavePng(frame!, Path.Combine(screenshots, "framed-study-light.png"));
                framed.Close();
            }
            finally
            {
                PlatformUi.OverrideIsMac = null;
            }
        });

        Assert.Equal(2 * (27 + (gmshPath is null ? 0 : 2)) + 1, frames);
    }

    // On a 2× (Retina) display the 3D image must cover the same area as at 1× (dragging):
    // drawing it with its DPI-scaled size as the source rectangle showed only its top-left
    // quarter, magnified, so grains spilled out of the cube outline.
    [Fact]
    public async Task SceneViewDrawsTheSameAtEveryScale()
    {
        await Headless.Run(() =>
        {
            var square = new[]
            {
                new Tessa.Desktop.Rendering.SceneTriangle(new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), 0xFFFF0000, 0, 7),
                new Tessa.Desktop.Rendering.SceneTriangle(new(0, 0, 0), new(1, 1, 0), new(0, 1, 0), 0xFFFF0000, 0, 7),
            };
            var view = new Tessa.Desktop.Controls.SceneView
            {
                Triangles = square, ShowCube = false,
                Camera = new Tessa.Desktop.Rendering.OrbitCamera(-90, 89, 0.6),
            };
            var window = new Window { Width = 300, Height = 300, Content = view };
            window.Show();
            // The red pixels' count and centre (in frame pixels).
            (int Count, double X, double Y) Red()
            {
                view.Camera = view.Camera; // re-render
                Dispatcher.UIThread.RunJobs();
                var frame = window.CaptureRenderedFrame()!;
                int w = frame.PixelSize.Width, h = frame.PixelSize.Height;
                var pixels = new int[w * h];
                var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { frame.CopyPixels(new PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), pixels.Length * 4, w * 4); }
                finally { handle.Free(); }
                // Red in either byte order (RGBA or BGRA): one outer channel bright, the rest dark.
                bool IsRed(int p) => ((p >> 8) & 255) < 90 && (((p >> 16) & 255) > 150) != ((p & 255) > 150);
                int count = 0;
                double sx = 0, sy = 0;
                for (int i = 0; i < pixels.Length; i++)
                    if (IsRed(pixels[i])) { count++; sx += i % w; sy += i / w; }
                return (count, sx / Math.Max(count, 1), sy / Math.Max(count, 1));
            }
            try
            {
                Tessa.Desktop.Controls.SceneView.RenderScalingOverride = 1;
                var one = Red();
                Tessa.Desktop.Controls.SceneView.RenderScalingOverride = 2;
                var two = Red();
                Assert.True(one.Count > 1000, $"{one}");
                Assert.InRange(two.Count, one.Count * 0.95, one.Count * 1.05);
                Assert.InRange(two.X, one.X - 3, one.X + 3);
                Assert.InRange(two.Y, one.Y - 3, one.Y + 3);
            }
            finally
            {
                Tessa.Desktop.Controls.SceneView.RenderScalingOverride = null;
                window.Close();
            }
        });
    }

#pragma warning disable CS0618 // screenshots only; the default PNG encoder is fine
    private static void SavePng(Avalonia.Media.Imaging.Bitmap frame, string path) => frame.Save(path);
#pragma warning restore CS0618
}
