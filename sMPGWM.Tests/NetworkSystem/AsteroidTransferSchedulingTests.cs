using System.Collections;
using System.Reflection;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class AsteroidTransferSchedulingTests
{
    [Test]
    public void ContinuousMiningCannotStarveQueuedFieldBaselines()
    {
        var world = new GameWorld();
        var network = new NetworkManager { GameWorld = world };
        try
        {
            var interestType = typeof(NetworkManager).GetNestedType("PeerAsteroidInterest", BindingFlags.NonPublic)!;
            var fieldType = typeof(NetworkManager).GetNestedType("OutgoingAsteroidField", BindingFlags.NonPublic)!;
            var interest = Activator.CreateInstance(interestType, true)!;
            var fields = Get<IDictionary>(interest, "Fields");
            var relevant = Get<List<int>>(interest, "Relevant");
            for (var id = 1; id <= 4; id++)
            {
                var field = Activator.CreateInstance(fieldType, true)!;
                var records = new AsteroidInstanceRecord[96];
                for (var slot = 0; slot < records.Length; slot++) records[slot] = new(id * 1000 + slot, id, 0, Vector2.Zero, 0);
                Set(field, "Baseline", new AsteroidBaseline(Guid.NewGuid(), id,
                    new[] { new AsteroidFieldRecord(id, 0, Vector2.Zero, records.Length) { Radius = 10 } }, records));
                if (id == 1)
                {
                    Set(field, "NextChunk", 3);
                    var completed = Get<AsteroidFieldAdmissionProgress>(field, "Admission");
                    completed.BeginTransmission();
                    completed.CompleteTransmission(0);
                    completed.AcknowledgeInstallation();
                    Get<HashSet<long>>(field, "Dirty").Add(1000);
                }
                fields.Add(id, field);
                relevant.Add(id);
            }
            var timeout = typeof(NetworkManager).GetMethod("HasAsteroidAdmissionTimedOut", BindingFlags.Static | BindingFlags.NonPublic)!;
            Assert.That(timeout.Invoke(null, new object[] { fields[2]!, ulong.MaxValue / 2, 60000 }), Is.False,
                "A queued baseline has no outstanding installation acknowledgement.");
            var select = typeof(NetworkManager).GetMethod("TrySelectAsteroidTransfer", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var args = new object?[] { interest, null };
            // Two packets per publication, with the first field continuously dirty.
            for (var publication = 0; publication < 6; publication++)
                for (var packet = 0; packet < 2; packet++)
                {
                    Assert.That(select.Invoke(network, args), Is.True);
                    var selected = args[1]!;
                    if (Get<AsteroidBaseline>(selected, "Baseline").Fields[0].FieldId != 1)
                    {
                        var progress = Get<AsteroidFieldAdmissionProgress>(selected, "Admission");
                        progress.BeginTransmission();
                        var next = Get<int>(selected, "NextChunk") + 1;
                        Set(selected, "NextChunk", next);
                        if (next == 3) progress.CompleteTransmission(0);
                    }
                }
            for (var id = 2; id <= 4; id++) Assert.That(Get<int>(fields[id]!, "NextChunk"), Is.EqualTo(3));
            Assert.That(timeout.Invoke(null, new object[] { fields[2]!, ulong.MaxValue / 2, 60000 }), Is.True,
                "A completed transfer must time out if its installation is never acknowledged.");
            var admission = Get<AsteroidFieldAdmissionProgress>(fields[2]!, "Admission");
            admission.AcknowledgeInstallation();
            Assert.That(timeout.Invoke(null, new object[] { fields[2]!, ulong.MaxValue / 2, 60000 }), Is.False,
                "Waiting for host readiness or catch-up is not an outstanding acknowledgement.");
            admission.TrySendSynchronization(0, 0);
            Assert.That(timeout.Invoke(null, new object[] { fields[2]!, ulong.MaxValue / 2, 60000 }), Is.True);
            Get<HashSet<long>>(fields[1]!, "Dirty").Clear();
            Assert.That(select.Invoke(network, args), Is.False);
            fields.Remove(4);
            relevant.Remove(4);
            Set(interest, "NextField", 4);
            Get<HashSet<long>>(fields[1]!, "Dirty").Add(1000);
            Assert.That(select.Invoke(network, args), Is.True);
            Assert.That(args[1], Is.SameAs(fields[1]));
        }
        finally { network.Free(); world.Free(); }
    }

    private static T Get<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
    private static void Set(object instance, string name, object value) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
}
