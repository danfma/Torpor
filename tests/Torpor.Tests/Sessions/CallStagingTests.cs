using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The staging of one call across trackers (ADR-0017, Decision 8): sets open once per tracker, and
/// publish all or none.
/// </summary>
public sealed class CallStagingTests
{
    [Test]
    public async Task TwoTrackersPublishTogetherAfterBothWereValidated()
    {
        var log = new List<string>();
        var staging = new CallStaging();

        staging.Open(new RecordingSet("parents", log));
        staging.Open(new RecordingSet("children", log));
        staging.Publish();

        await Assert
            .That(string.Join(",", log))
            .IsEqualTo(
                "parents.open,children.open,parents.validate,children.validate,parents.publish,children.publish"
            );
    }

    [Test]
    public async Task AFailedValidationOfTheSecondPublishesNeitherAndDropsBoth()
    {
        var log = new List<string>();
        var staging = new CallStaging();

        staging.Open(new RecordingSet("parents", log));
        staging.Open(new RecordingSet("children", log, failsValidation: true));

        await Assert.That(staging.Publish).Throws<InvalidOperationException>();

        await Assert
            .That(string.Join(",", log))
            .IsEqualTo(
                "parents.open,children.open,parents.validate,children.validate,parents.drop,children.drop"
            );
    }

    [Test]
    public async Task TwoStatementsIntoTheSameTrackerOpenItsSetOnce()
    {
        var log = new List<string>();
        var staging = new CallStaging();
        var children = new RecordingSet("children", log);

        staging.Open(children);
        staging.Open(children);
        staging.Drop();

        await Assert.That(string.Join(",", log)).IsEqualTo("children.open,children.drop");
    }

    [Test]
    public async Task RootAndSubtypeStagingTargetDeduplicateUnderOneOpen()
    {
        var log = new List<string>();
        var staging = new CallStaging();
        var root = new RecordingSet("root", log);
        var subtype = new ForwardingSet(root);

        staging.Open(root);
        staging.Open(subtype.StagingTarget);
        staging.Publish();

        await Assert.That(string.Join(",", log)).IsEqualTo("root.open,root.validate,root.publish");
    }

    private sealed class ForwardingSet(IEntityStaging target)
    {
        public IEntityStaging StagingTarget => target;
    }

    private sealed class RecordingSet(string name, List<string> log, bool failsValidation = false)
        : IEntityStaging
    {
        public void OpenStaging() => log.Add($"{name}.open");

        public void DropStaged() => log.Add($"{name}.drop");

        public void PublishStaged() => log.Add($"{name}.publishStaged");

        public void ThrowIfUnpublishable()
        {
            log.Add($"{name}.validate");

            if (failsValidation)
            {
                throw new InvalidOperationException("already tracked");
            }
        }

        public void PublishValidated() => log.Add($"{name}.publish");
    }
}
