using Andor.Onboarding.Domain.ValueObjects;

namespace Andor.Onboarding.Domain.Tests.SignupRequests;

public class SignupValueObjectTests
{
    [Fact]
    public void SignupRequestId_LoadsFromAGuidStringAndConvertsBothWays()
    {
        var guid = Guid.NewGuid();

        var id = SignupRequestId.Load(guid.ToString());

        id.Value.Should().Be(guid);
        id.ToString().Should().Be(guid.ToString());
        Guid converted = id;
        converted.Should().Be(guid);
        SignupRequestId implicitId = guid;
        implicitId.Should().Be(SignupRequestId.Load(guid));
    }

    [Fact]
    public void SignupRequestId_RejectsAnInvalidGuid()
    {
        var load = () => SignupRequestId.Load("not-a-guid");

        load.Should().Throw<ArgumentException>().WithParameterName("value");
    }

    [Fact]
    public void SignupRequestId_NewIsUniqueAndEmptyIsEmpty()
    {
        SignupRequestId.New().Should().NotBe(SignupRequestId.New());
        SignupRequestId.Empty.Value.Should().Be(Guid.Empty);
    }

    [Fact]
    public void VerificationCode_NewIsSixDigits()
    {
        var code = VerificationCode.New();

        code.Value.Should().MatchRegex("^[0-9]{6}$");
        code.ToString().Should().Be(code.Value);
    }

    [Fact]
    public void VerificationCode_ConvertsFromAndToStrings()
    {
        VerificationCode code = "123456";
        string text = code;

        text.Should().Be("123456");
        code.Should().Be(VerificationCode.Load("123456"));
        VerificationCode.Empty.Value.Should().BeEmpty();
    }
}
