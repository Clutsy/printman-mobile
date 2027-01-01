using Printman.Services;

namespace Printman.Tests.Services;

[TestClass]
public sealed class QueuePollPolicyTests
{
    [TestMethod]
    public void NextDelay_IsFastWhileJobsExist()
    {
        Assert.AreEqual(QueuePollPolicy.ActiveInterval, QueuePollPolicy.NextDelay(1));
        Assert.AreEqual(QueuePollPolicy.ActiveInterval, QueuePollPolicy.NextDelay(25));
    }

    [TestMethod]
    public void NextDelay_BacksOffWhenQueueIsEmpty()
    {
        Assert.AreEqual(QueuePollPolicy.IdleInterval, QueuePollPolicy.NextDelay(0));
        Assert.AreEqual(QueuePollPolicy.IdleInterval, QueuePollPolicy.NextDelay(-1));
    }

    [TestMethod]
    public void IdleInterval_IsSlowerThanActiveInterval()
    {
        Assert.IsTrue(QueuePollPolicy.IdleInterval > QueuePollPolicy.ActiveInterval);
    }
}
