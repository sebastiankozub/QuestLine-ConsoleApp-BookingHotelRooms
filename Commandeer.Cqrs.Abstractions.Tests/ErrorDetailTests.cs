using Commandeer.Cqrs.Abstractions;

namespace Commandeer.Cqrs.Abstractions.Tests;

public class ErrorDetailTests
{
    [Test]
    public void EmptyField_IsAllowed_NullsThrow()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new ErrorDetail("", "stay is too long").Field, Is.Empty);
            Assert.That(() => new ErrorDetail(null!, "m"), Throws.ArgumentNullException);
            Assert.That(() => new ErrorDetail("f", null!), Throws.ArgumentNullException);
        });
    }
}
