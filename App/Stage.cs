namespace IdlePocket;

// Plays animations on the player's own character, with the same commands a player would type.
internal sealed class Stage(IGame game, IPenumbra penumbra)
{
    const double Step = .45;
    (Slot Slot, int Tries, double At)? going;

    // Returns what the player has to do first when the game cannot show it right now.
    internal string? Play(Slot slot)
    {
        going = null;
        if (!slot.IsPose)
        {
            if (slot.Command == "") return "This emote has no command. Start it from the emote list.";
            if (!game.Unlocked(slot.Emote)) return $"You have not unlocked {slot.Name} yet.";
            if (game.Posture != Kind.Standing) return $"Stand up to play {slot.Name}.";
            game.Run(slot.Command + " motion");
            return null;
        }
        if (slot.Kind != game.Posture)
        {
            if (slot.Kind != Kind.Ground || game.Posture != Kind.Standing)
                return slot.Kind switch { Kind.Standing => "Stand still to see it.", Kind.Chair => "Sit on a chair to see it.", Kind.Ground => "Sit on the ground to see it.", _ => "Lie down in a bed to see it." };
            game.Run("/groundsit motion");
            going = (slot, 0, game.Now + 1.6);
            return null;
        }
        // Drawing the character again loads the new file for the pose it is already in.
        if (game.Pose(slot.Kind) == slot.Index) penumbra.Redraw();
        else going = (slot, 0, game.Now);
        return null;
    }

    // Changes pose until the wanted one comes up.
    internal void Tick()
    {
        if (going is not { } g || game.Now < g.At) return;
        if (game.Posture != g.Slot.Kind || game.Pose(g.Slot.Kind) == g.Slot.Index || g.Tries > 8) { going = null; return; }
        game.Run("/changepose");
        going = (g.Slot, g.Tries + 1, game.Now + Step);
    }
}
