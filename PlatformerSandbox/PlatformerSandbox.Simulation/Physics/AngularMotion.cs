using PlatformerSandbox.Foundation.Geometry;

namespace PlatformerSandbox.Simulation.Physics;

/// <summary>Committed world-space rotation: radians and radians/sec, positive CCW.
/// Inputs accumulate for exactly one successful tick. PB02A is free rotation only.</summary>
public readonly record struct AngularMotion(double Angle, double Velocity, double PendingTorque, double PendingImpulse)
{
    public static double Normalize(double angle)
    {
        if (!double.IsFinite(angle)) throw new ArgumentOutOfRangeException(nameof(angle));
        return Math.IEEERemainder(angle, Math.Tau);
    }
    public static double BoxInertia(double mass, Vector2D halfExtents)
    {
        // Uniform rectangular lamina: I = m(w²+h²)/12.
        double inertia = mass * (halfExtents.X * halfExtents.X + halfExtents.Y * halfExtents.Y) / 3;
        if (!double.IsFinite(mass) || mass <= 0 || halfExtents.X <= 0 || halfExtents.Y <= 0 ||
            !double.IsFinite(inertia) || inertia <= 0) throw new ArgumentOutOfRangeException(nameof(mass));
        return inertia;
    }
    public static double DiskInertia(double mass,double radius)
    {
        double inertia=mass*radius*radius/2;
        if(!double.IsFinite(inertia)||inertia<=0||mass<=0||radius<=0)throw new ArgumentOutOfRangeException(nameof(mass));
        return inertia;
    }
    public static double Cross(Vector2D offset, Vector2D force) => Finite(offset.X * force.Y - offset.Y * force.X);
    internal static double Finite(double value) => double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), "Non-finite angular state/input.");
    internal AngularMotion Advance(double inertia, double damping, double dt)
    {
        double velocity = Finite((Velocity + PendingImpulse / inertia + PendingTorque / inertia * dt) * Math.Exp(-damping * dt));
        return new(Normalize(Angle + velocity * dt), velocity, 0, 0);
    }
    public Vector2D TransformOffset(Vector2D offset)
    {
        double c = Math.Cos(Angle), s = Math.Sin(Angle);
        return new(c * offset.X - s * offset.Y, s * offset.X + c * offset.Y);
    }
    public Aabb Envelope(Vector2D center, Vector2D halfExtents)
    {
        double c = Math.Abs(Math.Cos(Angle)), s = Math.Abs(Math.Sin(Angle));
        return Aabb.FromCenterAndHalfExtents(center, new(c * halfExtents.X + s * halfExtents.Y, s * halfExtents.X + c * halfExtents.Y));
    }
}
