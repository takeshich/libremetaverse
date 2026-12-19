namespace LibreMetaverse
{
    public class ConnectionSettings
    {
        public string LoginServer = Settings.AgniLoginServer;
        /// <summary>Allow a bounded public grid-info request on non-Second Life logins. Disabled by default.</summary>
        public bool AutoDetectOpenSim { get; set; }
        public bool MfaEnabled = false;
    }
}
