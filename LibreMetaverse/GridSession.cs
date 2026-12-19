// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace LibreMetaverse
{
    // One instance per login attempt. Grid information only applies to the initial seed.
    internal sealed class GridSession
    {
        private static readonly HttpClient GridInfo = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false
        }) { MaxResponseContentBufferSize = 65536, Timeout = TimeSpan.FromSeconds(2) };

        private Uri? initialSeed;
        internal bool CanUseRegionEvidence { get; private set; }

        internal static bool IsSecondLife(Uri uri)
        {
            var host = uri.IdnHost.TrimEnd('.');
            foreach (string domain in new[] { "lindenlab.com", "secondlife.com" })
                if (host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                    host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal async Task IdentifyAsync(Uri login, Uri seed, CancellationToken token, HttpClient? http = null)
        {
            if ((login.Scheme != "https" && login.Scheme != "http") || login.UserInfo.Length != 0 ||
                IsSecondLife(login) || IsSecondLife(seed)) return;

            try
            {
                var endpoint = new Uri(login, "/get_grid_info");
                using var response = await (http ?? GridInfo).GetAsync(endpoint, token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return;
                using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536
                });
                var root = XDocument.Load(reader).Root;
                if (root?.Name != "gridinfo") return;
                var platform = root.Element("platform");
                if (platform == null || platform.HasElements || platform.ElementsAfterSelf("platform").Any()
                    || !string.Equals(platform.Value.Trim(), "OpenSim", StringComparison.OrdinalIgnoreCase)) return;
                token.ThrowIfCancellationRequested();
                initialSeed = seed;
                CanUseRegionEvidence = true;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is XmlException ||
                                       ex is OperationCanceledException || ex is InvalidOperationException)
            {
                // Optional discovery must not turn a successful login into a failure.
            }
        }

        internal bool TakeInitialSeed(Uri seed) =>
            ReferenceEquals(Interlocked.CompareExchange(ref initialSeed, null, seed), seed);

        internal static bool SupportedVersion(string version) =>
            version == "OpenSim 0.9.3.1" || version?.StartsWith("OpenSim 0.9.3.1 ", StringComparison.Ordinal) == true;
    }
}
