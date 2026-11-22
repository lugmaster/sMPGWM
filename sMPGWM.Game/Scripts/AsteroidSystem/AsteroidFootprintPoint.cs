namespace sMPGWM.Scripts.AsteroidSystem;

internal readonly record struct AsteroidFootprintPoint(double X, double Y)
{
    public static AsteroidFootprintPoint operator -(AsteroidFootprintPoint left, AsteroidFootprintPoint right) => new(left.X - right.X, left.Y - right.Y);
    public static AsteroidFootprintPoint operator +(AsteroidFootprintPoint left, AsteroidFootprintPoint right) => new(left.X + right.X, left.Y + right.Y);
    public static AsteroidFootprintPoint operator *(AsteroidFootprintPoint value, double scale) => new(value.X * scale, value.Y * scale);
}
