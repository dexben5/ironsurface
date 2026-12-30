using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using HelixToolkit.Geometry;
using HelixToolkit.Wpf;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;
using MeshGeometry3D = System.Windows.Media.Media3D.MeshGeometry3D;

namespace IronSurface.App.Rendering;

public sealed record SurfaceRenderOptions(
    ColormapType Colormap,
    ExtrapolationMode Extrapolation,
    WeightUnit DisplayUnit,
    bool ShowPoints,
    bool ShowWireframe,
    bool ShowContours,
    bool ShowDropLines,
    bool IsDarkMode);

public sealed class BuiltScene
{
    public Model3DGroup SurfaceGroup { get; } = new();
    public Model3DGroup PointsGroup { get; } = new();
    public Model3DGroup CageGroup { get; } = new();
    public List<BillboardTextVisual3D> Labels { get; } = new();
    public Dictionary<GeometryModel3D, DataPoint3D> PointHitMap { get; } = new();
    public GeometryModel3D? SurfaceMeshModel { get; set; }
    public CoordinateMapper? Mapper { get; init; }
}

public static class SurfaceSceneBuilder
{
    private readonly record struct ScenePalette(
        Color GridColor,
        Color AxisEdgeColor,
        Color WireColor,
        Color ContourColor,
        Color DropLineColor,
        Color LabelFg,
        Color TitleFg,
        Color PointCoreColor,
        byte PointGlowAlpha,
        Color CrosshairColor);

    private static readonly ScenePalette LightPalette = new(
        GridColor: Color.FromArgb(135, 182, 192, 206),
        AxisEdgeColor: Color.FromArgb(220, 96, 110, 128),
        WireColor: Color.FromArgb(95, 51, 65, 85),
        ContourColor: Color.FromArgb(215, 255, 255, 255),
        DropLineColor: Color.FromArgb(125, 116, 130, 148),
        LabelFg: Color.FromRgb(74, 85, 104),
        TitleFg: Color.FromRgb(0, 103, 192),
        PointCoreColor: Color.FromRgb(36, 46, 62),
        PointGlowAlpha: 95,
        CrosshairColor: Color.FromRgb(0, 103, 192));

    private static readonly ScenePalette DarkPalette = new(
        GridColor: Color.FromArgb(115, 76, 92, 116),
        AxisEdgeColor: Color.FromArgb(220, 134, 152, 178),
        WireColor: Color.FromArgb(85, 226, 232, 240),
        ContourColor: Color.FromArgb(205, 255, 255, 255),
        DropLineColor: Color.FromArgb(115, 110, 130, 156),
        LabelFg: Color.FromRgb(186, 198, 214),
        TitleFg: Color.FromRgb(96, 205, 255),
        PointCoreColor: Color.FromRgb(236, 242, 250),
        PointGlowAlpha: 130,
        CrosshairColor: Color.FromRgb(96, 205, 255));

    private static ScenePalette GetPalette(bool isDarkMode) => isDarkMode ? DarkPalette : LightPalette;

    public static BuiltScene Build(SurfaceResult result, SurfaceRenderOptions options)
    {
        var palette = GetPalette(options.IsDarkMode);
        if (result.Mode == SurfaceMode.Empty)
            return BuildEmptyScene(palette);

        var mapper = new CoordinateMapper(result);
        var scene = new BuiltScene { Mapper = mapper };

        BuildAxisCage(scene, mapper, options.DisplayUnit, palette);

        if (result.Mode is SurfaceMode.Surface or SurfaceMode.Ribbon)
        {
            BuildSurfaceMesh(scene, result, mapper, options);

            if (options.ShowWireframe)
                BuildWireframe(scene, result, mapper, options, palette);

            if (options.ShowContours && result.Contours.Count > 0)
                BuildContours(scene, result, mapper, palette);

            if (result.IsoRepCurve.Count >= 2)
                BuildIsoRepSlice(scene, result, mapper);
        }
        else if (result.Mode == SurfaceMode.Line && result.DataPoints.Count == 2)
        {
            var a = mapper.Map(result.DataPoints[0].DayOffset, result.DataPoints[0].Reps, result.DataPoints[0].WeightDisplay);
            var b = mapper.Map(result.DataPoints[1].DayOffset, result.DataPoints[1].Reps, result.DataPoints[1].WeightDisplay);
            var tube = new MeshBuilder(false, false);
            tube.AddCylinder(V(a), V(b), 0.08f, 12);
            var mat = new DiffuseMaterial(new SolidColorBrush(Colormap.Sample(options.Colormap, 0.7)));
            scene.SurfaceGroup.Children.Add(new GeometryModel3D(ToWpfMesh(tube), mat) { BackMaterial = mat });
        }

        if (options.ShowDropLines)
            BuildDropLines(scene, result, mapper, palette);

        if (options.ShowPoints)
            BuildDataPoints(scene, result, mapper, options, palette);

        return scene;
    }

    /// <summary>
    /// Builds a lightweight 3D crosshair + axis-projection drop lines at a probed surface coordinate.
    /// </summary>
    public static Model3DGroup BuildCrosshair(Point3D surfacePt, bool isDarkMode)
    {
        var palette = GetPalette(isDarkMode);
        var group = new Model3DGroup();
        var mb = new MeshBuilder(false, false);

        double x = Math.Clamp(surfacePt.X, 0, CoordinateMapper.SizeX);
        double y = Math.Clamp(surfacePt.Y, 0, CoordinateMapper.SizeY);
        double z = Math.Clamp(surfacePt.Z, 0, CoordinateMapper.SizeZ);
        double zLift = z + 0.04;

        // Vertical drop line to floor
        if (z > 0.02)
            mb.AddCylinder(new Vector3((float)x, (float)y, 0f), new Vector3((float)x, (float)y, (float)z), 0.024f, 6);

        // Floor projection lines connecting directly to Date (X) and Reps (Y) axes
        mb.AddCylinder(new Vector3((float)x, 0f, 0.01f), new Vector3((float)x, (float)y, 0.01f), 0.022f, 5);
        mb.AddCylinder(new Vector3(0f, (float)y, 0.01f), new Vector3((float)x, (float)y, 0.01f), 0.022f, 5);

        // Subtle back-wall Z reference ticks
        mb.AddCylinder(new Vector3(0f, (float)CoordinateMapper.SizeY, (float)z), new Vector3(0.32f, (float)CoordinateMapper.SizeY, (float)z), 0.028f, 5);

        // Crisp + crosshair resting just above the surface
        const double arm = 0.52;
        double x0 = Math.Max(0, x - arm);
        double x1 = Math.Min(CoordinateMapper.SizeX, x + arm);
        double y0 = Math.Max(0, y - arm);
        double y1 = Math.Min(CoordinateMapper.SizeY, y + arm);
        mb.AddCylinder(new Vector3((float)x0, (float)y, (float)zLift), new Vector3((float)x1, (float)y, (float)zLift), 0.026f, 6);
        mb.AddCylinder(new Vector3((float)x, (float)y0, (float)zLift), new Vector3((float)x, (float)y1, (float)zLift), 0.026f, 6);

        // Center marker sphere right on the surface
        mb.AddSphere(new Vector3((float)x, (float)y, (float)zLift), 0.115f, 12, 8);

        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(palette.CrosshairColor)));
        mat.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(180, palette.CrosshairColor.R, palette.CrosshairColor.G, palette.CrosshairColor.B))));
        mat.Freeze();

        group.Children.Add(new GeometryModel3D(ToWpfMesh(mb), mat));
        group.Freeze();
        return group;
    }

    private static BuiltScene BuildEmptyScene(ScenePalette palette)
    {
        var scene = new BuiltScene();
        double sx = CoordinateMapper.SizeX;
        double sy = CoordinateMapper.SizeY;
        double sz = CoordinateMapper.SizeZ;

        var lines = new MeshBuilder(false, false);
        for (int i = 0; i <= 6; i++)
        {
            double x = sx * i / 6.0;
            lines.AddBox(new Vector3((float)x, (float)(sy / 2), 0f), 0.02f, (float)sy, 0.02f);
        }
        for (int j = 0; j <= 4; j++)
        {
            double y = sy * j / 4.0;
            lines.AddBox(new Vector3((float)(sx / 2), (float)y, 0f), (float)sx, 0.02f, 0.02f);
        }

        var gridMat = new DiffuseMaterial(new SolidColorBrush(palette.GridColor));
        gridMat.Freeze();
        scene.CageGroup.Children.Add(new GeometryModel3D(ToWpfMesh(lines), gridMat));

        AddAxesEdges(scene, sx, sy, sz, palette);
        AddTitleLabel(scene, new Point3D(sx * 0.5, -1.15, 0), "Date (X) →", palette);
        AddTitleLabel(scene, new Point3D(-1.25, sy * 0.5, 0), "Reps (Y) ↗", palette);
        AddTitleLabel(scene, new Point3D(-0.25, sy + 0.25, sz + 0.65), "Weight (Z) ↑", palette);
        return scene;
    }

    private static void BuildSurfaceMesh(
        BuiltScene scene,
        SurfaceResult result,
        CoordinateMapper mapper,
        SurfaceRenderOptions options)
    {
        int gx = result.GridX;
        int gy = result.GridY;
        var positions = new Point3DCollection(gx * gy);
        var uvs = new PointCollection(gx * gy);
        var normals = new Vector3DCollection(gx * gy);

        double wSpan = Math.Max(1.0, mapper.MaxWeight - mapper.MinWeight);

        // Pre-map positions for smooth normal calculation
        var worldPts = new Point3D[gx, gy];
        for (int i = 0; i < gx; i++)
        {
            for (int j = 0; j < gy; j++)
            {
                worldPts[i, j] = mapper.Map(result.XCoords[i], result.YCoords[j], result.Heights[i, j]);
            }
        }

        for (int i = 0; i < gx; i++)
        {
            double u = (double)i / (gx - 1);
            for (int j = 0; j < gy; j++)
            {
                double v = (double)j / (gy - 1);
                positions.Add(worldPts[i, j]);
                uvs.Add(new Point(u, v));

                // Central finite differences for buttery smooth shading
                var dx = (i > 0 && i < gx - 1)
                    ? worldPts[i + 1, j] - worldPts[i - 1, j]
                    : (i == 0 ? worldPts[1, j] - worldPts[0, j] : worldPts[gx - 1, j] - worldPts[gx - 2, j]);
                var dy = (j > 0 && j < gy - 1)
                    ? worldPts[i, j + 1] - worldPts[i, j - 1]
                    : (j == 0 ? worldPts[i, 1] - worldPts[i, 0] : worldPts[i, gy - 1] - worldPts[i, gy - 2]);

                var n = Vector3D.CrossProduct(dx, dy);
                if (n.LengthSquared > 1e-12) n.Normalize();
                else n = new Vector3D(0, 0, 1);
                normals.Add(n);
            }
        }

        var indices = new Int32Collection((gx - 1) * (gy - 1) * 6);
        bool clipHull = options.Extrapolation == ExtrapolationMode.ConvexHullClip && result.Mode == SurfaceMode.Surface;

        for (int i = 0; i < gx - 1; i++)
        {
            for (int j = 0; j < gy - 1; j++)
            {
                if (clipHull)
                {
                    bool inside =
                        result.InHull[i, j] ||
                        result.InHull[i + 1, j] ||
                        result.InHull[i + 1, j + 1] ||
                        result.InHull[i, j + 1];
                    if (!inside) continue;
                }

                int idx00 = i * gy + j;
                int idx10 = (i + 1) * gy + j;
                int idx11 = (i + 1) * gy + (j + 1);
                int idx01 = i * gy + (j + 1);

                indices.Add(idx00);
                indices.Add(idx10);
                indices.Add(idx11);

                indices.Add(idx00);
                indices.Add(idx11);
                indices.Add(idx01);
            }
        }

        var mesh = new MeshGeometry3D
        {
            Positions = positions,
            TextureCoordinates = uvs,
            Normals = normals,
            TriangleIndices = indices
        };
        mesh.Freeze();

        // Build high-res premultiplied BGRA texture for smooth color gradient & per-pixel confidence fade
        var texture = BuildSurfaceTexture(result, mapper, options, wSpan);
        var imageBrush = new ImageBrush(texture)
        {
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Stretch = Stretch.Fill
        };
        RenderOptions.SetBitmapScalingMode(imageBrush, BitmapScalingMode.HighQuality);
        imageBrush.Freeze();

        var materialGroup = new MaterialGroup();
        materialGroup.Children.Add(new DiffuseMaterial(imageBrush));
        materialGroup.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(65, 255, 255, 255)), 24));
        materialGroup.Freeze();

        var backMatGroup = new MaterialGroup();
        backMatGroup.Children.Add(new DiffuseMaterial(imageBrush));
        backMatGroup.Freeze();

        var surfaceModel = new GeometryModel3D(mesh, materialGroup) { BackMaterial = backMatGroup };
        scene.SurfaceMeshModel = surfaceModel;
        scene.SurfaceGroup.Children.Add(surfaceModel);
    }

    private static WriteableBitmap BuildSurfaceTexture(
        SurfaceResult result,
        CoordinateMapper mapper,
        SurfaceRenderOptions options,
        double wSpan)
    {
        const int texW = 256;
        const int texH = 192;
        var bitmap = new WriteableBitmap(texW, texH, 96, 96, PixelFormats.Pbgra32, null);
        var pixels = new byte[texW * texH * 4];

        int gx = result.GridX;
        int gy = result.GridY;
        bool useFade = options.Extrapolation == ExtrapolationMode.ConfidenceFade &&
                       result.Mode == SurfaceMode.Surface &&
                       result.NormalizedHull.Count >= 3;
        const double twoSigmaSq = 2.0 * SurfaceBuilder.ConfidenceSigma * SurfaceBuilder.ConfidenceSigma;

        for (int py = 0; py < texH; py++)
        {
            double v = (double)py / (texH - 1);
            double fy = v * (gy - 1);
            int y0 = Math.Min(gy - 2, (int)Math.Floor(fy));
            double ty = fy - y0;

            for (int px = 0; px < texW; px++)
            {
                double u = (double)px / (texW - 1);
                double fx = u * (gx - 1);
                int x0 = Math.Min(gx - 2, (int)Math.Floor(fx));
                double tx = fx - x0;

                double h = Bilerp(result.Heights, x0, y0, tx, ty);

                // Evaluate C1-smooth hull distance per pixel so fade edges are completely free of grid stair-stepping
                double conf = 1.0;
                if (useFade)
                {
                    double outDist = ConvexHull2D.DistanceOutside(result.NormalizedHull, new Point2D(u, v));
                    conf = Math.Exp(-(outDist * outDist) / twoSigmaSq);
                }

                double tColor = Math.Clamp((h - mapper.MinWeight) / wSpan, 0.0, 1.0);
                double alphaFactor = useFade
                    ? Math.Clamp(0.28 + conf * 0.66, 0.28, 0.94)
                    : 0.92;

                var c = Colormap.Sample(options.Colormap, tColor);
                byte a = (byte)Math.Round(alphaFactor * 255);

                // Premultiplied alpha for Pbgra32
                int offset = (py * texW + px) * 4;
                pixels[offset + 0] = (byte)Math.Round(c.B * alphaFactor);
                pixels[offset + 1] = (byte)Math.Round(c.G * alphaFactor);
                pixels[offset + 2] = (byte)Math.Round(c.R * alphaFactor);
                pixels[offset + 3] = a;
            }
        }

        bitmap.WritePixels(new Int32Rect(0, 0, texW, texH), pixels, texW * 4, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private static void BuildWireframe(
        BuiltScene scene,
        SurfaceResult result,
        CoordinateMapper mapper,
        SurfaceRenderOptions options,
        ScenePalette palette)
    {
        var mb = new MeshBuilder(false, false);
        int gx = result.GridX;
        int gy = result.GridY;
        int stepX = Math.Max(1, gx / 18);
        int stepY = Math.Max(1, gy / 14);
        bool clipHull = options.Extrapolation == ExtrapolationMode.ConvexHullClip && result.Mode == SurfaceMode.Surface;
        const double lift = 0.015;
        const float radius = 0.012f;

        void AddSeg(int i1, int j1, int i2, int j2)
        {
            if (clipHull && !(result.InHull[i1, j1] && result.InHull[i2, j2])) return;
            var p1 = mapper.Map(result.XCoords[i1], result.YCoords[j1], result.Heights[i1, j1]);
            var p2 = mapper.Map(result.XCoords[i2], result.YCoords[j2], result.Heights[i2, j2]);
            p1.Z += lift;
            p2.Z += lift;
            mb.AddCylinder(V(p1), V(p2), radius, 4);
        }

        for (int i = 0; i < gx; i += stepX)
            for (int j = 0; j < gy - 1; j++)
                AddSeg(i, j, i, j + 1);

        for (int j = 0; j < gy; j += stepY)
            for (int i = 0; i < gx - 1; i++)
                AddSeg(i, j, i + 1, j);

        var mat = new DiffuseMaterial(new SolidColorBrush(palette.WireColor));
        mat.Freeze();
        scene.SurfaceGroup.Children.Add(new GeometryModel3D(ToWpfMesh(mb), mat));
    }

    private static void BuildContours(BuiltScene scene, SurfaceResult result, CoordinateMapper mapper, ScenePalette palette)
    {
        var mb = new MeshBuilder(false, false);
        const double lift = 0.024;
        const float radius = 0.016f;

        foreach (var seg in result.Contours)
        {
            var p1 = mapper.Map(seg.X1, seg.Y1, seg.Z1);
            var p2 = mapper.Map(seg.X2, seg.Y2, seg.Z2);
            p1.Z += lift;
            p2.Z += lift;
            mb.AddCylinder(V(p1), V(p2), radius, 5);
        }

        var mat = new EmissiveMaterial(new SolidColorBrush(palette.ContourColor));
        mat.Freeze();
        scene.SurfaceGroup.Children.Add(new GeometryModel3D(ToWpfMesh(mb), mat));
    }

    private static void BuildIsoRepSlice(BuiltScene scene, SurfaceResult result, CoordinateMapper mapper)
    {
        var mb = new MeshBuilder(false, false);
        const double lift = 0.045;
        const float radius = 0.042f;

        for (int i = 0; i < result.IsoRepCurve.Count - 1; i++)
        {
            var a = result.IsoRepCurve[i];
            var b = result.IsoRepCurve[i + 1];
            var p1 = mapper.Map(a.DayOffset, a.Reps, a.Weight);
            var p2 = mapper.Map(b.DayOffset, b.Reps, b.Weight);
            p1.Z += lift;
            p2.Z += lift;
            mb.AddCylinder(V(p1), V(p2), radius, 8);
        }

        var mat = new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(255, 110, 92)));
        mat.Freeze();
        scene.SurfaceGroup.Children.Add(new GeometryModel3D(ToWpfMesh(mb), mat));
    }

    private static void BuildDropLines(BuiltScene scene, SurfaceResult result, CoordinateMapper mapper, ScenePalette palette)
    {
        var mb = new MeshBuilder(false, false);
        const float radius = 0.014f;

        foreach (var pt in result.DataPoints)
        {
            var top = mapper.Map(pt.DayOffset, pt.Reps, pt.WeightDisplay);
            var bottom = new Point3D(top.X, top.Y, 0);
            if (top.Z > 0.05)
                mb.AddCylinder(V(bottom), V(top), radius, 4);
        }

        var mat = new DiffuseMaterial(new SolidColorBrush(palette.DropLineColor));
        mat.Freeze();
        scene.PointsGroup.Children.Add(new GeometryModel3D(ToWpfMesh(mb), mat));
    }

    private static void BuildDataPoints(
        BuiltScene scene,
        SurfaceResult result,
        CoordinateMapper mapper,
        SurfaceRenderOptions options,
        ScenePalette palette)
    {
        double wSpan = Math.Max(1.0, mapper.MaxWeight - mapper.MinWeight);
        float radius = result.DataPoints.Count > 120 ? 0.115f : result.DataPoints.Count > 50 ? 0.14f : 0.175f;

        foreach (var pt in result.DataPoints)
        {
            var pos = mapper.Map(pt.DayOffset, pt.Reps, pt.WeightDisplay);
            var mb = new MeshBuilder(false, false);
            mb.AddSphere(V(pos), radius, 12, 8);

            double t = Math.Clamp((pt.WeightDisplay - mapper.MinWeight) / wSpan, 0.0, 1.0);
            var color = Colormap.Sample(options.Colormap, t);

            // Crisp contrast-tuned sphere with subtle colormap glow so points read clearly in both themes
            var matGroup = new MaterialGroup();
            matGroup.Children.Add(new DiffuseMaterial(new SolidColorBrush(palette.PointCoreColor)));
            matGroup.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromArgb(palette.PointGlowAlpha, color.R, color.G, color.B))));
            matGroup.Children.Add(new SpecularMaterial(new SolidColorBrush(Colors.White), 60));
            matGroup.Freeze();

            var model = new GeometryModel3D(ToWpfMesh(mb), matGroup);
            scene.PointsGroup.Children.Add(model);
            scene.PointHitMap[model] = pt;
        }
    }

    private static void BuildAxisCage(BuiltScene scene, CoordinateMapper mapper, WeightUnit unit, ScenePalette palette)
    {
        double sx = CoordinateMapper.SizeX;
        double sy = CoordinateMapper.SizeY;
        double sz = CoordinateMapper.SizeZ;

        var gridLines = new MeshBuilder(false, false);
        const float thin = 0.016f;

        // X (Date) ticks — 5 evenly spaced ticks
        const int xTicks = 5;
        for (int i = 0; i < xTicks; i++)
        {
            double frac = (double)i / (xTicks - 1);
            double x = frac * sx;
            // Floor & back wall gridlines
            gridLines.AddBox(new Vector3((float)x, (float)(sy * 0.5), 0f), thin, (float)sy, thin);
            gridLines.AddBox(new Vector3((float)x, (float)sy, (float)(sz * 0.5)), thin, thin, (float)sz);

            double dayVal = mapper.MinDay + frac * (mapper.MaxDay - mapper.MinDay);
            var date = mapper.DayOffsetToDate(dayVal);
            string text = (mapper.MaxDay - mapper.MinDay) > 200
                ? date.ToString("MMM yy")
                : date.ToString("MMM d");
            AddTickLabel(scene, new Point3D(x, -0.52, -0.1), text, palette);
        }

        // Y (Reps) ticks — nice integer ticks
        double repSpan = mapper.MaxReps - mapper.MinReps;
        int repStep = repSpan <= 6 ? 1 : repSpan <= 12 ? 2 : repSpan <= 20 ? 3 : 5;
        int firstRep = (int)Math.Ceiling(mapper.MinReps);
        for (int r = firstRep; r <= (int)Math.Floor(mapper.MaxReps); r += repStep)
        {
            double y = mapper.MapY(r);
            gridLines.AddBox(new Vector3((float)(sx * 0.5), (float)y, 0f), (float)sx, thin, thin);
            gridLines.AddBox(new Vector3(0f, (float)y, (float)(sz * 0.5)), thin, thin, (float)sz);
            AddTickLabel(scene, new Point3D(-0.55, y, -0.1), $"{r}", palette);
        }

        // Z (Weight) ticks — nice rounded step
        double zStep = ContourBuilder.ChooseNiceStep(mapper.MaxWeight - mapper.MinWeight, 5);
        double firstZ = Math.Ceiling(mapper.MinWeight / zStep) * zStep;
        for (double w = firstZ; w <= mapper.MaxWeight + 0.01; w += zStep)
        {
            double z = mapper.MapZ(w);
            gridLines.AddBox(new Vector3((float)(sx * 0.5), (float)sy, (float)z), (float)sx, thin, thin);
            gridLines.AddBox(new Vector3(0f, (float)sy * 0.5f, (float)z), thin, (float)sy, thin);
            AddTickLabel(scene, new Point3D(-0.78, sy + 0.25, z), $"{w:0}", palette);
        }

        var gridMat = new DiffuseMaterial(new SolidColorBrush(palette.GridColor));
        gridMat.Freeze();
        scene.CageGroup.Children.Add(new GeometryModel3D(ToWpfMesh(gridLines), gridMat));

        AddAxesEdges(scene, sx, sy, sz, palette);

        string unitLabel = WeightConverter.UnitLabel(unit);
        AddTitleLabel(scene, new Point3D(sx * 0.5, -1.25, -0.2), "DATE (X) →", palette);
        AddTitleLabel(scene, new Point3D(-1.35, sy * 0.5, -0.2), "REPS (Y) ↗", palette);
        // Position weight title cleanly above the Z-axis top so it never overlaps tick numbers at any orbit angle
        AddTitleLabel(scene, new Point3D(-0.25, sy + 0.25, sz + 0.65), $"WEIGHT ({unitLabel}) ↑", palette);
    }

    private static void AddAxesEdges(BuiltScene scene, double sx, double sy, double sz, ScenePalette palette)
    {
        var edges = new MeshBuilder(false, false);
        const float t = 0.032f;

        // X axis edge (front floor)
        edges.AddBox(new Vector3((float)(sx * 0.5), 0f, 0f), (float)sx, t, t);
        // Y axis edge (left floor)
        edges.AddBox(new Vector3(0f, (float)(sy * 0.5), 0f), t, (float)sy, t);
        // Z axis edge (left-back vertical for clean readability)
        edges.AddBox(new Vector3(0f, (float)sy, (float)(sz * 0.5)), t, t, (float)sz);
        // Subtle framing back/right bottom edges
        edges.AddBox(new Vector3((float)(sx * 0.5), (float)sy, 0f), (float)sx, t * 0.7f, t * 0.7f);
        edges.AddBox(new Vector3((float)sx, (float)(sy * 0.5), 0f), t * 0.7f, (float)sy, t * 0.7f);

        var mat = new DiffuseMaterial(new SolidColorBrush(palette.AxisEdgeColor));
        mat.Freeze();
        scene.CageGroup.Children.Add(new GeometryModel3D(ToWpfMesh(edges), mat));
    }

    private static Vector3 V(Point3D p) => new((float)p.X, (float)p.Y, (float)p.Z);

    private static MeshGeometry3D ToWpfMesh(MeshBuilder mb)
    {
        var positions = new Point3DCollection(mb.Positions.Count);
        foreach (var v in mb.Positions)
            positions.Add(new Point3D(v.X, v.Y, v.Z));

        var indices = new Int32Collection(mb.TriangleIndices.Count);
        foreach (var i in mb.TriangleIndices)
            indices.Add(i);

        var mesh = new MeshGeometry3D
        {
            Positions = positions,
            TriangleIndices = indices
        };
        mesh.Freeze();
        return mesh;
    }

    private static void AddTickLabel(BuiltScene scene, Point3D pos, string text, ScenePalette palette)
    {
        scene.Labels.Add(new BillboardTextVisual3D
        {
            Position = pos,
            Text = text,
            Foreground = new SolidColorBrush(palette.LabelFg),
            Background = Brushes.Transparent,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium
        });
    }

    private static void AddTitleLabel(BuiltScene scene, Point3D pos, string text, ScenePalette palette)
    {
        scene.Labels.Add(new BillboardTextVisual3D
        {
            Position = pos,
            Text = text,
            Foreground = new SolidColorBrush(palette.TitleFg),
            Background = Brushes.Transparent,
            FontSize = 12.5,
            FontWeight = FontWeights.Bold
        });
    }

    private static double Bilerp(double[,] grid, int x0, int y0, double tx, double ty)
    {
        double c00 = grid[x0, y0];
        double c10 = grid[x0 + 1, y0];
        double c01 = grid[x0, y0 + 1];
        double c11 = grid[x0 + 1, y0 + 1];

        double a = c00 + (c10 - c00) * tx;
        double b = c01 + (c11 - c01) * tx;
        return a + (b - a) * ty;
    }
}
