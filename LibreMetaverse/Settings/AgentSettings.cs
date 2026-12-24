namespace LibreMetaverse
{
    public class AgentSettings
    {
        public bool SendUpdates = true;
        /// <summary>Send FinishAnim on receipt of stand-up, pre-jump and landing animations.
        /// Disable only when the application signals completion during playback.</summary>
        public bool AutoFinishAnimations = true;
        public bool SendUpdatesRegularly = true;
        public bool SendAppearance = true;
        public bool SendThrottle = true;
        public bool DisableUpdateDuplicateCheck = true;
        public bool MultipleSims = false;
    }
}
