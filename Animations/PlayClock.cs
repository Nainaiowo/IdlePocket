namespace IdlePocket;

// Follows the game's position in the playing animation and learns where it really restarts.
// Dance mods often leave an outdated length in the file, so the measured value is the one to trust.
internal sealed class PlayClock
{
    string key = "";
    float last, scale = 1;
    double lastAt, moved, elapsed;
    int end;

    internal float Frame { get; private set; }
    internal int? Restart { get; private set; }

    internal void Tick(string playing, float raw, double now)
    {
        if (playing != key)
        {
            key = playing;
            scale = 1; moved = elapsed = 0; end = 0; Restart = null;
        }
        else if (now - lastAt is > 0 and < 0.5)
        {
            float step = raw - last;
            if (step < 0)
            {
                // Two matching restarts in a row rule out the player starting the emote again.
                int length = (int)Math.Round(last * scale);
                if (length >= FaceTrack.MinLength && Math.Abs(length - end) <= 3) Restart = Math.Max(length, end);
                end = length;
            }
            else
            {
                moved += step; elapsed += now - lastAt;
                // Accept a clock in frames or in seconds.
                if (elapsed > 0.5) scale = moved / elapsed > 5 ? 1 : FaceTrack.Rate;
            }
        }
        last = raw; lastAt = now;
        Frame = raw * scale;
    }
}
