using System.Net;
using System.Reflection;
using NUnit.Framework;

namespace LibreMetaverse.Tests;

public class ReloginSimulatorTests
{
    [Test]
    public void ReplaceDisconnectedInstanceAtSameEndpointOnlyOnce()
    {
        using var client = new GridClient();
        var endpoint = new IPEndPoint(IPAddress.Loopback, 9015);
        using var previous = new Simulator(client, endpoint, 1, 256, 256);
        using var current = new Simulator(client, endpoint, 1, 256, 256);
        var network = client.Network;
        network.CurrentSim = previous;
        int changes = 0;
        network.SimChanged += (_, _) => changes++;
        var set = typeof(NetworkManager).GetMethod("SetCurrentSim", BindingFlags.NonPublic | BindingFlags.Instance)!;
        set.Invoke(network, new object?[] { current, null });
        set.Invoke(network, new object?[] { current, null });
        Assert.That(network.CurrentSim, Is.SameAs(current));
        Assert.That(changes, Is.EqualTo(1));
    }
}
