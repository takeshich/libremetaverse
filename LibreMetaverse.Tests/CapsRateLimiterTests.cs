using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace LibreMetaverse.Tests
{
    [TestFixture]
    public class CapsRateLimiterTests
    {
        private const string Endpoint = "https://example.invalid/caps/asset";

        [TestCase("ViewerAsset", "?texture_id=1", true)]
        [TestCase("GetMesh2", "?mesh_id=1", true)]
        [TestCase("GetTexture", "?texture_id=2", true)]
        [TestCase("ViewerAsset", "/other?mesh_id=1", false)]
        [TestCase("ViewerAsset", "extra?texture_id=1", false)]
        [TestCase("Unknown", "?texture_id=1", false)]
        public async Task AssetRequestUsesRegisteredEndpoint(string name, string suffix, bool asset)
        {
            using var limiter = CreateLimiter();
            limiter.RegisterCapUri(name, new Uri(Endpoint));
            var knownAsset = new Uri("https://example.invalid/known");
            limiter.RegisterCapUri("GetMesh", knownAsset);
            using var first = await limiter.AcquireAsync(new Uri(Endpoint + suffix));
            using var second = await limiter.AcquireAsync(knownAsset);
            using var other = await limiter.AcquireAsync(new Uri("https://other.invalid/caps/asset?mesh_id=3"));
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(second.IsAcquired, Is.EqualTo(!asset));
            Assert.That(other.IsAcquired, Is.EqualTo(asset));
        }

        [Test]
        public async Task ExplicitRegistrationWinsOverAssetPath()
        {
            using var limiter = CreateLimiter();
            limiter.RegisterCapUri("ViewerAsset", new Uri(Endpoint));
            var exact = new Uri(Endpoint + "?mesh_id=1");
            limiter.RegisterCapUri("Unknown", exact);
            using var first = await limiter.AcquireAsync(exact);
            using var asset = await limiter.AcquireAsync(new Uri(Endpoint));
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(asset.IsAcquired, Is.True);
        }

        private static CapsRateLimiter CreateLimiter()
        {
            // One token in each bucket. A second request to the same bucket cannot queue.
            var one = new CapsRateLimiterOptions
            {
                TokenLimit = 1, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromMinutes(1), QueueLimit = 0
            };
            return new CapsRateLimiter(new Dictionary<CapsCategory, CapsRateLimiterOptions>
            {
                [CapsCategory.AssetFetch] = one, [CapsCategory.Default] = one
            });
        }
    }
}
