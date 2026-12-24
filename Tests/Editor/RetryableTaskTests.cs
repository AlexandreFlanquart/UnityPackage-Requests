using System;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MyUnityPackage.Requests.Tests
{
    public class RetryableTaskTests
    {
        private int _attempts;

        [SetUp]
        public void SetUp() => _attempts = 0;

        [Test]
        public void AfterAnImmediateFailure_TheNextCallTriesAgain()
        {
            var task = new RetryableTask(() => ++_attempts == 1
                ? Task.FromException(new Exception("first attempt"))
                : Task.CompletedTask);

            Assert.IsTrue(task.RunAsync().IsFaulted);
            Assert.IsTrue(task.RunAsync().IsCompletedSuccessfully);
            Assert.AreEqual(2, _attempts);
        }

        [Test]
        public void AfterALateFailure_TheNextCallTriesAgain()
        {
            var first = new TaskCompletionSource<bool>();
            var task = new RetryableTask(() => ++_attempts == 1 ? first.Task : Task.CompletedTask);

            Task attempt = task.RunAsync();
            first.SetException(new Exception("first attempt"));

            Assert.IsTrue(attempt.IsFaulted);
            Assert.IsTrue(task.RunAsync().IsCompletedSuccessfully);
        }

        [Test]
        public void ConcurrentCalls_ShareTheRunningAttempt()
        {
            var running = new TaskCompletionSource<bool>();
            var task = new RetryableTask(() =>
            {
                _attempts++;
                return running.Task;
            });

            Assert.AreSame(task.RunAsync(), task.RunAsync());
            Assert.AreEqual(1, _attempts);
        }

        [Test]
        public void ASuccess_IsNotRunAgain()
        {
            var task = new RetryableTask(() =>
            {
                _attempts++;
                return Task.CompletedTask;
            });

            task.RunAsync();
            task.RunAsync();

            Assert.AreEqual(1, _attempts);
        }
    }
}
