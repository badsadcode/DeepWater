namespace DeepWater.Sim;

/// <summary>Engine telegraph positions. The value is the ordered fraction of maximum rpm.</summary>
public enum TelegraphOrder
{
    FullAstern = -4,
    HalfAstern = -3,
    SlowAstern = -2,
    DeadSlowAstern = -1,
    Stop = 0,
    DeadSlowAhead = 1,
    SlowAhead = 2,
    HalfAhead = 3,
    FullAhead = 4,
    NavigationFull = 5,
}

public static class Telegraph
{
    public static double RpmFraction(TelegraphOrder order) => order switch
    {
        TelegraphOrder.FullAstern => -0.8,
        TelegraphOrder.HalfAstern => -0.6,
        TelegraphOrder.SlowAstern => -0.4,
        TelegraphOrder.DeadSlowAstern => -0.25,
        TelegraphOrder.Stop => 0,
        TelegraphOrder.DeadSlowAhead => 0.25,
        TelegraphOrder.SlowAhead => 0.4,
        TelegraphOrder.HalfAhead => 0.6,
        TelegraphOrder.FullAhead => 0.8,        // manoeuvring full
        TelegraphOrder.NavigationFull => 1.0,   // sea speed, engine on its load programme
        _ => 0,
    };

    public static TelegraphOrder Step(TelegraphOrder order, int delta) =>
        (TelegraphOrder)Math.Clamp((int)order + delta, (int)TelegraphOrder.FullAstern, (int)TelegraphOrder.NavigationFull);

    public static string Label(TelegraphOrder order) => order switch
    {
        TelegraphOrder.FullAstern => "FULL ASTERN",
        TelegraphOrder.HalfAstern => "HALF ASTERN",
        TelegraphOrder.SlowAstern => "SLOW ASTERN",
        TelegraphOrder.DeadSlowAstern => "DEAD SLOW ASTERN",
        TelegraphOrder.Stop => "STOP",
        TelegraphOrder.DeadSlowAhead => "DEAD SLOW AHEAD",
        TelegraphOrder.SlowAhead => "SLOW AHEAD",
        TelegraphOrder.HalfAhead => "HALF AHEAD",
        TelegraphOrder.FullAhead => "FULL AHEAD",
        TelegraphOrder.NavigationFull => "NAV FULL",
        _ => "?",
    };
}

/// <summary>Everything about the ship that changes while it sails. Plain data: this is what gets saved.</summary>
public sealed class ShipState
{
    public double East { get; set; }
    public double North { get; set; }
    public double Heading { get; set; }          // rad, nautical
    public double Surge { get; set; }            // u, m/s
    public double Sway { get; set; }             // v, m/s (+ = to starboard)
    public double YawRate { get; set; }          // r, rad/s (+ = bow to starboard)
    public double Rpm { get; set; }              // fraction of max, signed
    public double Rudder { get; set; }           // rad, actual blade angle
    public double RudderOrder { get; set; }      // rad, where the wheel is
    public TelegraphOrder Telegraph { get; set; } = TelegraphOrder.Stop;
    public double BowThruster { get; set; }      // -1..1, + pushes the bow to starboard
    public bool AutopilotOn { get; set; }
    public double AutopilotHeading { get; set; } // rad

    public double SpeedOverGround => Math.Sqrt(Surge * Surge + Sway * Sway);
    public double SpeedKnots => Surge * SeaFrame.KnotsPerMetrePerSecond;

    /// <summary>Course over ground (rad): where the ship is actually going, drift included.</summary>
    public double CourseOverGround => SeaFrame.WrapHeading(Heading + Math.Atan2(Sway, Surge));

    public ShipState Clone() => (ShipState)MemberwiseClone();
}

/// <summary>Wind blowing FROM a direction (nautical rad) at a speed (m/s).</summary>
public readonly record struct Wind(double From, double Speed)
{
    public static Wind Calm => new(0, 0);

    /// <summary>Air velocity relative to the ship (m/s east, north): the wind a flag on deck feels.</summary>
    public (double East, double North) ApparentOver(ShipState ship)
    {
        var (we, wn) = SeaFrame.HeadingVector(From + Math.PI); // air moves towards From + π
        var (se, sn) = SeaFrame.HeadingVector(ship.CourseOverGround);
        return (we * Speed - se * ship.SpeedOverGround, wn * Speed - sn * ship.SpeedOverGround);
    }

    /// <summary>Apparent wind from dead ahead (m/s): positive when the air streams aft along the deck.</summary>
    public double HeadwindOver(ShipState ship)
    {
        var (ae, an) = ApparentOver(ship);
        var (fe, fn) = SeaFrame.HeadingVector(ship.Heading);
        return -(ae * fe + an * fn);
    }
}

/// <summary>Propulsion, steering and manoeuvring coefficients. Tuned in tests/ShipDynamicsTests.cs.</summary>
public sealed record ManoeuvringParticulars
{
    public double MaxThrust { get; init; } = 3.6e6;            // N at max rpm, ahead
    public double AsternThrustFactor { get; init; } = 0.65;
    public double RpmRate { get; init; } = 1.0 / 90;           // fraction of max per second (0→full in 90 s)
    public double RudderMax { get; init; } = SeaFrame.Rad(35);
    public double RudderRate { get; init; } = SeaFrame.Rad(2.5); // rad/s: SOLAS wants 35°→30° in ≤ 28 s
    public double RudderArea { get; init; } = 80;              // m²
    public double PropWash { get; init; } = 0.6;               // how much propeller race helps the rudder at low speed
    public double BowThrusterForce { get; init; } = 3.0e5;     // N (~30 t)
    public double BowThrusterPosition { get; init; } = 0.42;   // fraction of L forward of midships
    public double BowThrusterCutoffSpeed { get; init; } = 2.6; // m/s (~5 kn): above this, the thruster just stirs water
    public double ServiceSpeed { get; init; } = 11.3;          // m/s at max rpm (~22 kn)
    public double SwayDamping { get; init; } = 1.6e6;          // N/(m/s)² quadratic cross-flow drag
    public double SwayLinearDamping { get; init; } = 2.0e6;    // N/(m/s)
    public double YawLinearDamping { get; init; } = 5.5e9;     // N·m per (rad/s)(m/s)
    public double YawQuadraticDamping { get; init; } = 2.0e12; // N·m per (rad/s)²
    public double TurnSpeedLoss { get; init; } = 0.035;        // fraction of Δ·|u·r| lost as drag in a turn
    public double WindCx { get; init; } = 0.7;
    public double WindCy { get; init; } = 0.9;
}

/// <summary>
/// Three-degree-of-freedom manoeuvring model (surge, sway, yaw). Big, slow and honest:
/// a laden ship takes minutes to gather way, kilometres to stop, and turns with the propeller
/// wash over the rudder, so a kick ahead steers even when you're barely moving.
///
/// It is deliberately simpler than a MMG model: no coupled hydrodynamic derivatives,
/// no shallow-water effects, no bank suction yet. Those slot in as extra force terms in
/// <see cref="Forces"/> when harbour handling needs them.
/// </summary>
public sealed class ShipDynamics
{
    public const double MaxStep = 0.1; // s

    public ShipDynamics(HullParticulars hull, ManoeuvringParticulars? manoeuvring = null)
    {
        Hull = hull;
        Manoeuvring = manoeuvring ?? new ManoeuvringParticulars();
        Condition = new FloatingCondition(150_000, hull.DesignDraft, 0, 18, 2, 27, 9_000, 1_500, 0);
    }

    public HullParticulars Hull { get; }
    public ManoeuvringParticulars Manoeuvring { get; }
    public ShipState State { get; set; } = new();
    public Wind Wind { get; set; } = Wind.Calm;

    /// <summary>Loading condition: mass, windage. Update after cargo moves.</summary>
    public FloatingCondition Condition { get; set; }

    private double Mass => Condition.DisplacementTonnes * 1000;

    /// <summary>Advances the simulation by <paramref name="dt"/> seconds, sub-stepping as needed.</summary>
    public void Step(double dt)
    {
        int steps = Math.Max(1, (int)Math.Ceiling(dt / MaxStep));
        double h = dt / steps;
        for (int i = 0; i < steps; i++) Integrate(h);
    }

    private void Integrate(double dt)
    {
        var s = State;
        var m = Manoeuvring;

        // Autopilot: a PD heading controller that moves the wheel, exactly like a helmsman would.
        if (s.AutopilotOn)
        {
            double err = SeaFrame.WrapDelta(s.AutopilotHeading - s.Heading);
            double order = 1.6 * err - 70.0 * s.YawRate;
            s.RudderOrder = Math.Clamp(order, -SeaFrame.Rad(20), SeaFrame.Rad(20));
        }

        // Actuators: rudder and engine move at finite rates.
        s.RudderOrder = Math.Clamp(s.RudderOrder, -m.RudderMax, m.RudderMax);
        s.Rudder = MoveTowards(s.Rudder, s.RudderOrder, m.RudderRate * dt);
        s.Rpm = MoveTowards(s.Rpm, Telegraph.RpmFraction(s.Telegraph), m.RpmRate * dt);

        var (x, y, n) = Forces(s);

        double mx = Mass * 1.05;                                // surge added mass ~5%
        double my = Mass * 1.8;                                 // sway added mass ~80%
        double iz = Mass * Math.Pow(0.25 * Hull.Length, 2) * 1.6;

        s.Surge += x / mx * dt;
        s.Sway += y / my * dt;
        s.YawRate += n / iz * dt;

        s.Heading = SeaFrame.WrapHeading(s.Heading + s.YawRate * dt);
        double sin = Math.Sin(s.Heading), cos = Math.Cos(s.Heading);
        s.East += (s.Surge * sin + s.Sway * cos) * dt;
        s.North += (s.Surge * cos - s.Sway * sin) * dt;
    }

    /// <summary>Body-frame forces (N) and yaw moment (N·m) for the current state.</summary>
    public (double X, double Y, double N) Forces(ShipState s)
    {
        var m = Manoeuvring;
        double u = s.Surge, v = s.Sway, r = s.YawRate;
        double L = Hull.Length;

        // Propeller: thrust ∝ n|n|, weaker astern.
        double thrust = m.MaxThrust * s.Rpm * Math.Abs(s.Rpm);
        if (s.Rpm < 0) thrust *= m.AsternThrustFactor;

        // Hull resistance balances max thrust at service speed: R = c·u|u|.
        double cx = m.MaxThrust / (m.ServiceSpeed * m.ServiceSpeed);
        double resistance = -cx * u * Math.Abs(u);
        double turnLoss = -m.TurnSpeedLoss * Mass * Math.Abs(u * r) * Math.Sign(u);

        // Rudder: lift from inflow = ship speed + propeller race (only when going ahead).
        double wash = s.Rpm > 0 ? m.PropWash * s.Rpm * s.Rpm * m.ServiceSpeed * m.ServiceSpeed : 0;
        double inflow2 = Math.Max(0, u * Math.Abs(u)) + wash;
        double lift = 0.5 * SeaFrame.WaterDensity * m.RudderArea * 2.2 * Math.Sin(s.Rudder) * inflow2;
        double rudderY = -lift;            // stern pushed to port when rudder is to starboard
        double rudderN = lift * (L / 2);   // ...so the bow swings to starboard

        // Bow thruster: fades out as speed builds.
        double btEff = Math.Clamp(1 - Math.Abs(u) / m.BowThrusterCutoffSpeed, 0, 1);
        double btY = m.BowThrusterForce * s.BowThruster * btEff;
        double btN = btY * m.BowThrusterPosition * L;

        // Hull damping.
        double swayDamp = -m.SwayDamping * v * Math.Abs(v) - m.SwayLinearDamping * v;
        double yawDamp = -m.YawLinearDamping * Math.Max(Math.Abs(u), 0.5) * r - m.YawQuadraticDamping * r * Math.Abs(r);

        // Wind on the exposed hull and container stacks, from the apparent wind.
        var (wx, wy, wn) = WindForces(s);

        return (thrust + resistance + turnLoss + wx,
                rudderY + btY + swayDamp + wy,
                rudderN + btN + yawDamp + wn);
    }

    public (double X, double Y, double N) WindForces(ShipState s)
    {
        if (Wind.Speed <= 0) return (0, 0, 0);
        // Air moves TOWARDS From + π.
        var (te, tn) = SeaFrame.HeadingVector(Wind.From + Math.PI);
        double airE = te * Wind.Speed, airN = tn * Wind.Speed;
        double sin = Math.Sin(s.Heading), cos = Math.Cos(s.Heading);
        double shipE = s.Surge * sin + s.Sway * cos, shipN = s.Surge * cos - s.Sway * sin;
        double relE = airE - shipE, relN = airN - shipN;
        // Into the body frame.
        double relU = relE * sin + relN * cos;   // + = air moving forward along the ship
        double relV = relE * cos - relN * sin;   // + = air moving to starboard
        var c = Condition;
        double q = 0.5 * SeaFrame.AirDensity;
        double fx = q * Manoeuvring.WindCx * c.FrontalWindage * relU * Math.Abs(relU);
        double fy = q * Manoeuvring.WindCy * c.LateralWindage * relV * Math.Abs(relV);
        return (fx, fy, fy * c.WindageCentre);
    }

    private static double MoveTowards(double current, double target, double maxDelta) =>
        Math.Abs(target - current) <= maxDelta ? target : current + Math.Sign(target - current) * maxDelta;
}
