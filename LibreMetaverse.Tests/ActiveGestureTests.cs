using System.Collections;
using LibreMetaverse.StructuredData;
using NUnit.Framework;

namespace LibreMetaverse.Tests;

public class ActiveGestureTests
{
    [Test]
    public void LoginReplacesGesturesAndIgnoresIncompleteEntries()
    {
        var reply = new LoginResponseData();
        var item = UUID.Random();
        var asset = UUID.Random();
        reply.Parse(new Hashtable {
            ["login"] = "true",
            ["gestures"] = new ArrayList {
                new Hashtable { ["item_id"] = item.ToString(), ["asset_id"] = asset.ToString() },
                new Hashtable { ["item_id"] = UUID.Random().ToString() }
            }
        });
        Assert.That(reply.Gestures.Count, Is.EqualTo(1));
        Assert.That(reply.Gestures[item], Is.EqualTo(asset));

        reply.Parse(new OSDMap {
            ["login"] = "true",
            ["gestures"] = new OSDArray {
                new OSDMap { ["item_id"] = asset, ["asset_id"] = item },
                new OSDMap { ["item_id"] = "invalid", ["asset_id"] = asset }
            }
        });
        Assert.That(reply.Gestures.Count, Is.EqualTo(1));
        Assert.That(reply.Gestures[asset], Is.EqualTo(item));
        reply.Parse(new Hashtable { ["login"] = "true" });
        Assert.That(reply.Gestures, Is.Empty);
    }
}
