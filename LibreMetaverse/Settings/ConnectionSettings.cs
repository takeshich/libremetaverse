namespace LibreMetaverse
{
    public class ConnectionSettings
    {
        public string LoginServer = Settings.AgniLoginServer;
        // Explicit login target. A custom URL alone does not identify OpenSim.
        public bool IsOpenSim { get; private set; }

        public void SetOpenSimTarget(string loginUri, bool openSim)
        {
            IsOpenSim = openSim && System.Uri.TryCreate(loginUri, System.UriKind.Absolute, out var uri)
                && (uri.Scheme == "http" || uri.Scheme == "https")
                && !MatchesDomain(uri, "lindenlab.com") && !MatchesDomain(uri, "secondlife.com");
        }

        private static bool MatchesDomain(System.Uri uri, string domain)
        {
            string host = uri.IdnHost.TrimEnd('.');
            return host.Equals(domain, System.StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + domain, System.StringComparison.OrdinalIgnoreCase);
        }

        public bool MfaEnabled = false;
    }
}
