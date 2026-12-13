using LFHub.Db;
using LFHub.Engine.Alarms;

namespace LFHub.Tests.Engine;

/// <summary>
/// Joint alarms: a joint snooze silences the joint alarms of its type on every phone of the
/// patient, and leaves every other alarm alone.
/// </summary>
public class JointSnoozeTests
{
    private static Alarm Alarm(AlarmType type, bool joint, Action<Alarm>? edit = null)
    {
        var alarm = LFHub.Engine.Alarms.Alarm.Create(type);
        alarm.Joint = joint;
        edit?.Invoke(alarm);
        return alarm;
    }

    private static Task SnoozeAsync(EngineHarness h, AlarmType type, TimeSpan for_, Guid? by = null) =>
        h.Store.SetJointSnoozeAsync(h.Patient.Id,
            new JointSnooze(type.RawValue(), h.Now + for_, by, "Phone A", h.Now));

    [Fact]
    public async Task JointSnooze_SilencesTheJointAlarmsOfItsTypeOnEveryPhoneUntilItEnds()
    {
        var h = new EngineHarness();
        var a = Alarm(AlarmType.Low, joint: true);
        var b = Alarm(AlarmType.Low, joint: true);
        var own = Alarm(AlarmType.Low, joint: false);
        h.AlarmDevice([a]);
        h.AlarmDevice([b]);
        h.AlarmDevice([own]);
        await SnoozeAsync(h, AlarmType.Low, TimeSpan.FromMinutes(30));

        h.Readings(90, 70);
        await h.ReconcileAsync();
        await h.NewDataAsync();
        Assert.Equal([own.Id], h.Apns.Alarms.Select(p => p.AlarmId));

        // Each phone's joint alarm fires again on the first reading after the snooze.
        h.Apns.Alarms.Clear();
        for (var i = 0; i < 6; i++)
        {
            h.NextReading(70);
            await h.NewDataAsync();
        }
        Assert.Equal(new[] { a.Id, b.Id }.Order(), h.Apns.Alarms.Select(p => p.AlarmId).Where(id => id != own.Id).Distinct().Order());
    }

    [Fact]
    public async Task JointSnooze_LeavesJointAlarmsOfOtherTypesAlone()
    {
        var h = new EngineHarness();
        var low = Alarm(AlarmType.Low, joint: true);
        h.AlarmDevice([low]);
        await SnoozeAsync(h, AlarmType.High, TimeSpan.FromMinutes(30));

        h.Readings(90, 70);
        await h.ReconcileAsync();
        await h.NewDataAsync();
        Assert.Equal([low.Id], h.Apns.Alarms.Select(p => p.AlarmId));
    }

    [Fact]
    public async Task JointSnooze_StopsAJointAlarmThatSounds()
    {
        var h = new EngineHarness();
        var low = Alarm(AlarmType.Low, joint: true);
        var device = h.AlarmDevice([low]);
        h.Readings(90, 70);
        await h.ReconcileAsync();
        await h.NewDataAsync();
        Assert.Equal(low.Id, device.ActiveAlarm?.AlarmId);

        await SnoozeAsync(h, AlarmType.Low, TimeSpan.FromMinutes(30));
        await h.FromAppAsync();
        Assert.Null(device.ActiveAlarm);
        Assert.Equal([(low.Id, LFHub.Apns.AlarmStopReason.Silenced)], h.Apns.Stops.Select(s => (s.AlarmId, s.Reason)));
    }

    [Fact]
    public async Task OwnSnooze_ThatEndsLaterHolds()
    {
        var h = new EngineHarness();
        var low = Alarm(AlarmType.Low, joint: true, a => a.SnoozedUntil = EngineHarness.Start.AddMinutes(60));
        h.AlarmDevice([low]);
        await SnoozeAsync(h, AlarmType.Low, TimeSpan.FromMinutes(10));

        h.Readings(90, 70);
        await h.ReconcileAsync();
        for (var i = 0; i < 4; i++)
        {
            h.NextReading(70);
            await h.NewDataAsync();
        }
        Assert.Empty(h.Apns.Alarms);
    }

    [Fact]
    public async Task CheckThatReadTheDeviceBeforeAJointSnooze_DoesNotSave()
    {
        var h = new EngineHarness();
        var low = Alarm(AlarmType.Low, joint: true);
        var device = h.AlarmDevice([low]);
        h.Readings(90, 70);
        await h.ReconcileAsync();
        h.Store.BeforeSave = () =>
        {
            h.Store.BeforeSave = null;
            SnoozeAsync(h, AlarmType.Low, TimeSpan.FromMinutes(30)).GetAwaiter().GetResult();
        };
        await h.NewDataAsync();
        Assert.Empty(h.Apns.Alarms);
        Assert.Null(device.ActiveAlarm);
    }
}
