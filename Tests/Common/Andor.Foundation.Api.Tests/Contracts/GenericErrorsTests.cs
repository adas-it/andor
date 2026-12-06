using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class GenericErrorsTests
{
    [Fact]
    public void EachError_HasItsCodeAndMessage()
    {
        const string processing = "Unfortunately an error occurred during the processing.";

        (ErrorModel Error, int Code, string Message)[] catalog =
        [
            (Errors.Generic(), 10_000, processing),
            (Errors.UnavailableFeatureFlag(), 10_001, "Unavailable FeatureFlag."),
            (Errors.ClientHttp(), 10_002, "Client HTTP error."),
            (Errors.Validation(), 10_003, "Unfortunately your request do not pass in our validation process."),
            (Errors.InvalidOperationOnPatch(), 10_004, "This operation are not valid on patch."),
            (Errors.InvalidPathOnPatch(), 10_005, "This path cannot be changed on patch."),
            (Errors.NotificationValuesError(), 10_006, "Error on creating a notification."),
            (Errors.GenericDataBaseError(), 10_007, processing),
            (Errors.NotAuthorized(), 10_008, "You are not authorized to perform this action."),
        ];

        foreach (var (error, code, message) in catalog)
        {
            error.Code.Value.Should().Be(code);
            error.Message.Should().Be(message);
            error.InnerMessage.Should().BeEmpty();
        }
    }
}
