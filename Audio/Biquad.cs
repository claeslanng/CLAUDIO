namespace Claudio.Audio;

/// <summary>A second-order Butterworth filter (RBJ audio-EQ cookbook), used to split
/// the waveform analysis into bass / mid / high bands. Two in series give 24 dB/octave.</summary>
public sealed class Biquad
{
    readonly float b0, b1, b2, a1, a2;
    float x1, x2, y1, y2;

    Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        this.b0 = (float)(b0 / a0); this.b1 = (float)(b1 / a0); this.b2 = (float)(b2 / a0);
        this.a1 = (float)(a1 / a0); this.a2 = (float)(a2 / a0);
    }

    const double Q = 0.7071067811865476; // Butterworth

    public static Biquad LowPass(double freq, int sampleRate)
    {
        double w = 2 * Math.PI * freq / sampleRate, cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * Q);
        return new Biquad((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static Biquad HighPass(double freq, int sampleRate)
    {
        double w = 2 * Math.PI * freq / sampleRate, cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * Q);
        return new Biquad((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public float Process(float x)
    {
        float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
        x2 = x1; x1 = x; y2 = y1; y1 = y;
        // Flush denormals in silent passages (they're very slow on some CPUs).
        if (y is > -1e-20f and < 1e-20f) y1 = 0;
        return y;
    }
}
