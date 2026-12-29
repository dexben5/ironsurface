using System.Windows.Media.Media3D;

namespace IronSurface.App.Rendering;

public enum CameraPreset
{
    Isometric,
    FrontDateWeight,
    SideRepsWeight,
    TopDateReps
}

public static class CameraPresets
{
    public static (Point3D Position, Vector3D LookDirection, Vector3D UpDirection) Get(CameraPreset preset)
    {
        var center = CoordinateMapper.CenterPoint;
        var up = new Vector3D(0, 0, 1);

        Point3D pos = preset switch
        {
            // Classic 3/4 view: camera stays inside x > 0 so left wall grid never crosses in front of surface
            CameraPreset.Isometric => new Point3D(1.8, -15.2, 10.8),
            // Looking straight along +Y so X (Date) vs Z (Weight) forms a classic 2D chart
            CameraPreset.FrontDateWeight => new Point3D(center.X, -19.5, center.Z + 0.6),
            // Looking straight along -X so Y (Reps) vs Z (Weight) shows strength curve
            CameraPreset.SideRepsWeight => new Point3D(25.5, center.Y, center.Z + 0.6),
            // Top-down heat map view of X (Date) vs Y (Reps)
            CameraPreset.TopDateReps => new Point3D(center.X, center.Y - 0.1, 22.0),
            _ => new Point3D(-6.2, -13.5, 11.2)
        };

        var look = center - pos;
        if (preset == CameraPreset.TopDateReps)
        {
            // Keep X horizontal and Y pointing up on screen from top-down view
            up = new Vector3D(0, 1, 0);
        }

        return (pos, look, up);
    }
}
