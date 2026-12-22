using Tessa.Design.Rendering;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Tessa.Desktop.Controls;
using Tessa.Desktop.Rendering;
using Tessa.Desktop.ViewModels;
using Tessa.Geometry;

namespace Tessa.Desktop.Tests;

// The plane handle's maths: screen movement → offset along the normal, edge drag → tilt.
[Collection("Headless")]
public sealed class PlaneGizmoTests
{
    private const float Ppu = 100; // pixels per world unit

    private static Vector2 ScreenOf(OrbitCamera camera, Vector3 p)
    {
        var q = camera.Project(p, new Vector3(0.5f), 0.87f, 400, 300);
        return new Vector2(q.X, q.Y);
    }

    // Moving the pointer along the normal's direction on screen moves the plane by the same
    // distance in the world, whatever the camera; moving it across does nothing.
    [Theory]
    [InlineData(-55, 28)]
    [InlineData(10, -40)]
    [InlineData(130, 5)]
    public void DraggingAlongTheNormalOnScreenMovesThePlaneByTheSameDistance(double azimuth, double elevation)
    {
        var camera = new OrbitCamera(azimuth, elevation, 1);
        float ppu = camera.Scale(400, 300, 0.87f);
        foreach (var n in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Normalize(new Vector3(1, 2, 3)) })
        {
            var p = new Vector3(0.3f, 0.6f, 0.4f);
            var delta = ScreenOf(camera, p + 0.1f * n) - ScreenOf(camera, p);
            if (delta.Length() < PlaneGizmo.FacingThreshold * 0.1f * ppu) continue; // faces the viewer
            Assert.Equal(0.1f, PlaneGizmo.AlongNormal(delta, camera.Basis, n, ppu), 3);
            var across = new Vector2(-delta.Y, delta.X);
            Assert.Equal(0f, PlaneGizmo.AlongNormal(across, camera.Basis, n, ppu), 4);
        }
    }

    // Looking along the normal, the plane is moved by dragging up (towards the viewer).
    [Fact]
    public void ANormalFacingTheViewerMovesByDraggingUp()
    {
        var camera = new OrbitCamera(-90, 89, 1);
        Assert.True(PlaneGizmo.ScreenAxis(camera.Basis, Vector3.UnitZ, Ppu).Length() < PlaneGizmo.FacingThreshold * Ppu);
        Assert.Equal(0.5f, PlaneGizmo.AlongNormal(new Vector2(0, -50), camera.Basis, Vector3.UnitZ, Ppu), 4);
        Assert.Equal(-0.5f, PlaneGizmo.AlongNormal(new Vector2(0, -50), camera.Basis, -Vector3.UnitZ, Ppu), 4);
    }

    // Lifting a point of the edge at distance r by r tilts the plane by 45° about its centre,
    // and that point stays on the tilted plane.
    [Fact]
    public void DraggingTheEdgeTiltsThePlaneAboutItsCentre()
    {
        var n = Vector3.UnitZ;
        var centre = new Vector3(0.5f, 0.5f, 0.5f);
        var grabbed = new Vector3(1, 0.5f, 0.5f);
        var arm = grabbed - centre;
        var tilted = PlaneGizmo.Tilt(n, arm, arm.Length(), 0.5f);
        Assert.Equal(1, tilted.Length(), 5);
        Assert.Equal(MathF.Cos(MathF.PI / 4), Vector3.Dot(tilted, n), 5);
        var lifted = grabbed + 0.5f * n;
        // The lifted point is on the plane through the centre (up to its distance: r·tan θ).
        Assert.Equal(0, Vector3.Dot(tilted, Vector3.Normalize(lifted - centre)), 5);
        var (azimuth, elevation) = PlaneGizmo.Angles(tilted);
        Assert.Equal(180, azimuth, 3);
        Assert.Equal(45, elevation, 3);
        // No drag, no tilt; a zero arm does nothing.
        Assert.Equal(n, PlaneGizmo.Tilt(n, arm, arm.Length(), 0));
        Assert.Equal(n, PlaneGizmo.Tilt(n, Vector3.Zero, 0, 0.3f));
    }

    [Theory]
    [InlineData(30, 35)]
    [InlineData(250, -60)]
    [InlineData(0, 0)]
    public void AnglesFollowSectionPlaneFromAngles(double azimuth, double elevation)
    {
        var expected = SectionPlane.FromAngles(azimuth, elevation, 0).Normal;
        var n = PlaneGizmo.Normal(azimuth, elevation);
        Assert.Equal((float)expected.X, n.X, 5);
        Assert.Equal((float)expected.Y, n.Y, 5);
        Assert.Equal((float)expected.Z, n.Z, 5);
        var (a, e) = PlaneGizmo.Angles(n);
        Assert.Equal(azimuth, a, 3);
        Assert.Equal(elevation, e, 3);
    }

    [Fact]
    public void ThePlaneCutsTheBoxInAConvexPolygon()
    {
        var quad = PlaneGizmo.BoxSection(Vector3.UnitZ, 0.5f, Vector3.Zero, Vector3.One);
        Assert.Equal(4, quad.Length);
        Assert.All(quad, p => Assert.Equal(0.5f, p.Z, 5));
        // Counter-clockwise seen from the normal's tip.
        double area = 0;
        for (int i = 0; i < quad.Length; i++)
            area += quad[i].X * quad[(i + 1) % 4].Y - quad[(i + 1) % 4].X * quad[i].Y;
        Assert.Equal(2, area, 4);

        var diagonal = Vector3.Normalize(Vector3.One);
        Assert.Equal(6, PlaneGizmo.BoxSection(diagonal, Vector3.Dot(diagonal, new Vector3(0.5f)), Vector3.Zero, Vector3.One).Length);
        // Through a corner only: no polygon; outside: none.
        Assert.Empty(PlaneGizmo.BoxSection(diagonal, 0, Vector3.Zero, Vector3.One));
        Assert.Empty(PlaneGizmo.BoxSection(Vector3.UnitX, 2, Vector3.Zero, Vector3.One));
        // A face of the box is a section too.
        Assert.Equal(4, PlaneGizmo.BoxSection(Vector3.UnitX, 1, Vector3.Zero, Vector3.One).Length);
    }

    [Fact]
    public void TheRangeOverTheUnitCubeIsTheCubeRange()
    {
        foreach (var n in new[] { Vector3.Normalize(new Vector3(1, -1, 0)), Vector3.Normalize(new Vector3(-2, 1, 3)), -Vector3.UnitZ })
        {
            var (lo, hi) = PlaneGizmo.Range(n, Vector3.Zero, Vector3.One);
            var (min, max) = PlaneSection.CubeRange(new Vec3(n.X, n.Y, n.Z));
            Assert.Equal(min, lo, 5);
            Assert.Equal(max, hi, 5);
        }
        Assert.Equal(0.25, new ScenePlane(Vector3.UnitZ, 0.25f, 0, 1).Position, 6);
        Assert.Equal(0.5, PlaneGizmo.PositionThrough(Vector3.Normalize(Vector3.One), new Vector3(0.5f), Vector3.Zero, Vector3.One), 5);
    }

    [Fact]
    public void TheLabelNamesTheAxisOrTheNormal()
    {
        Assert.Equal("z = 0.500", SceneView.PlaneLabel(new ScenePlane(Vector3.UnitZ, 0.5f, 0, 1)));
        Assert.Equal("x = 0.250", SceneView.PlaneLabel(new ScenePlane(-Vector3.UnitX, -0.25f, -1, 0)));
        Assert.Equal("n · p = 0.700", SceneView.PlaneLabel(new ScenePlane(Vector3.Normalize(Vector3.One), 0.7f, 0, 1.732f)));
        Assert.Equal("az 0° · el 90°", SceneView.PlaneLabel(new ScenePlane(Vector3.UnitZ, 0.5f, 0, 1), tilting: true));
    }

    // In the view: dragging the handle moves the plane, dragging off the plane still orbits,
    // the arrow keys nudge it.
    [Fact]
    public async Task TheHandleMovesThePlaneAndTheRestStillOrbits()
    {
        await Headless.Run(() =>
        {
            var edits = new List<PlaneEdit>();
            var view = new SceneView
            {
                ShowCube = true,
                Plane = new ScenePlane(Vector3.UnitZ, 0.5f, 0, 1),
                PlaneCommand = new RelayCommand<PlaneEdit>(e => edits.Add(e)),
            };
            var window = new Window { Width = 400, Height = 400, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var camera = view.Camera;
                var q = camera.Project(new Vector3(0.5f), new Vector3(0.5f), MathF.Sqrt(3) / 2, view.Bounds.Width, view.Bounds.Height);
                var handle = view.TranslatePoint(new Point(q.X, q.Y), window)!.Value;
                window.MouseDown(handle, MouseButton.Left);
                window.MouseMove(handle + new Point(0, -20));
                window.MouseMove(handle + new Point(0, -40));
                window.MouseUp(handle + new Point(0, -40), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.NotEmpty(edits);
                Assert.True(edits[^1].Position > 0.55, $"{edits[^1]}");
                Assert.Null(edits[^1].Azimuth);
                Assert.Equal(camera, view.Camera);

                // Off the plane: orbit, no plane edit.
                int count = edits.Count;
                var corner = view.TranslatePoint(new Point(20, 20), window)!.Value;
                window.MouseDown(corner, MouseButton.Left);
                window.MouseMove(corner + new Point(30, 0));
                window.MouseUp(corner + new Point(30, 0), MouseButton.Left);
                Assert.Equal(count, edits.Count);
                Assert.NotEqual(camera.Azimuth, view.Camera.Azimuth);

                // Keys (the view has focus after the click).
                Assert.True(view.IsFocused);
                window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
                Assert.Equal(0.51, edits[^1].Position, 6);
                window.KeyPress(Key.Down, RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
                Assert.Equal(0.4, edits[^1].Position, 6);
                window.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
                Assert.Equal(1, edits[^1].Azimuth!.Value, 6);
                Assert.Equal(90, edits[^1].Elevation!.Value, 6);

                // A thumbnail's plane is not interactive.
                view.ShowsPlaneHandle = false;
                count = edits.Count;
                window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
                Assert.Equal(count, edits.Count);
            }
            finally
            {
                window.Close();
            }
        });
    }
}

// Legends come from the colour maps the pictures use.
public sealed class LegendTests
{
    private static SectionViewModel Cube() =>
        new TessellationViewModel(Path.Combine(Headless.RepoRoot, "tests", "Tessa.RegressionTests", "Fixtures", "neper", "cube-rodrigues.tess")).Section;

    [Fact]
    public void ColourMapsInterpolateBetweenTheirStops()
    {
        Assert.Equal(Colormaps.Viridis[0].Color, Colormaps.Sample(Colormaps.Viridis, -1));
        Assert.Equal(Colormaps.Viridis[^1].Color, Colormaps.Sample(Colormaps.Viridis, 2));
        Assert.Equal(Colormaps.Viridis[4].Color, Colormaps.Sample(Colormaps.Viridis, 0.5));
        var between = Colormaps.Sample(Colormaps.Cividis, 1 / 16.0);
        Assert.InRange(between.B, Colormaps.Cividis[0].Color.B, Colormaps.Cividis[1].Color.B);
        Assert.Equal(Colormaps.Diverging[2].Color, Colormaps.Sample(Colormaps.Diverging, 0.5));
        foreach (var (degrees, color) in Colormaps.QualityStops)
            Assert.Equal(color, SectionViewModel.QualityColor(degrees));
        Assert.Equal("cividis", Colormaps.Name(ScalarColormap.Cividis));
        Assert.Same(Colormaps.Cividis, Colormaps.Stops(ScalarColormap.Cividis));
    }

    [Fact]
    public void TheLegendIsGeneratedFromTheColourMap()
    {
        var section = Cube();
        Assert.Equal(SectionLegend.Ipf, section.Legend);
        Assert.True(section.ShowsLegend);
        Assert.False(section.ShowsLegendBar);

        section.Coloring = SectionColoring.Propensity;
        Assert.Same(Colormaps.ScalarStops, section.LegendStops);
        Assert.Equal(Colormaps.Name(Colormaps.Scalar), section.LegendScaleName);
        Assert.Equal([0, 0.5, 1], section.LegendTicks.Select(t => t.Offset));
        Assert.Equal(["0.000", "0.500", "1.000"], section.LegendTicks.Select(t => t.Label));
        Assert.True(section.ShowsScalarChoice);

        section.Coloring = SectionColoring.FractionError;
        Assert.Same(Colormaps.Diverging, section.LegendStops);
        Assert.Equal(["−100%", "0", "+100%"], section.LegendTicks.Select(t => t.Label));
        Assert.Equal([Colormaps.NoValue], section.LegendSwatches.Select(s => s.Color));

        section.Coloring = SectionColoring.ElementQuality;
        Assert.Same(Colormaps.Quality, section.LegendStops);
        Assert.Equal([0, 0.125, 0.25, 0.5, 1], section.LegendTicks.Select(t => t.Offset));
        Assert.Equal(["0°", "5°", "10°", "20°", "≥ 40°"], section.LegendTicks.Select(t => t.Label));

        section.Coloring = SectionColoring.Phase;
        Assert.Empty(section.LegendStops);
        Assert.Equal([Colormaps.Matrix, Colormaps.Lamella], section.LegendSwatches.Select(s => s.Color));

        section.Coloring = SectionColoring.Grain;
        Assert.False(section.ShowsLegend);
    }

    [Fact]
    public void CividisReplacesViridisInTheLegend()
    {
        var section = Cube();
        section.Coloring = SectionColoring.Propensity;
        var before = Colormaps.Scalar;
        try
        {
            Colormaps.Scalar = ScalarColormap.Cividis;
            section.RefreshColormap();
            Assert.Same(Colormaps.Cividis, section.LegendStops);
            Assert.Equal("cividis", section.LegendScaleName);
        }
        finally
        {
            Colormaps.Scalar = before;
        }
    }

    // The 3D view's edits: one update, a tilt makes the plane oblique, a point it passes
    // through sets the position over the domain's range.
    [Fact]
    public void ThePlaneMovesAndTiltsFromTheView()
    {
        var section = Cube();
        Assert.Equal(SectionMode.ThreeD, section.Mode);
        Assert.True(section.Is3D && section.ShowsInset);
        Assert.NotNull(section.ViewPlane);
        Assert.NotEmpty(section.SceneTriangles);

        int updates = 0;
        section.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SectionViewModel.Shapes)) updates++; };
        section.MovePlaneCommand.Execute(new PlaneEdit(0.25));
        Assert.Equal((0.25, "z = 0.250", 1), (section.Position, section.PlaneText, updates));
        Assert.Equal(0.25f, section.ViewPlane!.Value.Offset, 5);

        updates = 0;
        section.MovePlaneCommand.Execute(new PlaneEdit(0.9, 30, 35, new Vector3(0.5f)));
        Assert.Equal(SectionAxis.Oblique, section.Axis);
        Assert.Equal((30, 35), (section.Azimuth, section.Elevation));
        Assert.Equal(0.5, section.Position, 5);
        Assert.Equal(1, updates);

        section.SwapViewsCommand.Execute(null);
        Assert.Equal(SectionMode.Section, section.Mode);
        Assert.True(section.ShowsSection);
        Assert.True(section.ShowsInset);
    }
}
