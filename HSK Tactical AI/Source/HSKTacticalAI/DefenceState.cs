using System.Collections.Generic;
using System.Linq;
using Verse;

namespace HSKTacticalAI
{
    /// <summary>
    /// Saves the NPC base defence state (DefenceLayers: per defending lord its starting strength, leader, reinforcement
    /// calls, keep and evacuation) with the game. Without it a reload in the middle of a base fight started the count
    /// afresh: the losses so far no longer counted towards the keep or the evacuation, and the reinforcement calls came
    /// again. The rest of the defence (posts, crews, holds, spotting marks) is rebuilt from the map within a few seconds.
    /// </summary>
    public class GameComponent_DefenceState : GameComponent
    {
        private List<DefenceLayers.BaseState> saved = new List<DefenceLayers.BaseState>();

        // a new game and a load both build a fresh Game: forget the last one here (FinalizeInit would run after the load)
        public GameComponent_DefenceState(Game game) { DefenceLayers.ResetForGame(); }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving) saved = DefenceLayers.states.Values.ToList();
            Scribe_Collections.Look(ref saved, "baseDefence", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                DefenceLayers.states.Clear();
                if (saved != null) foreach (var st in saved) if (st != null && st.lordId != 0) DefenceLayers.states[st.lordId] = st;
            }
        }
    }
}