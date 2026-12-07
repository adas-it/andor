using Andor.Foundation.ServerServices;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace Andor.Foundation.Infrastructure.Tests;

public class MyJpifTests
{
    [Fact]
    public void GetJsonPatchInputFormatter_ReturnsTheNewtonsoftPatchFormatterThatReadsJsonPatch()
    {
        var formatter = MyJpif.GetJsonPatchInputFormatter();

        formatter.Should().BeOfType<NewtonsoftJsonPatchInputFormatter>();
        formatter.SupportedMediaTypes.Should().Contain("application/json-patch+json");
    }
}
