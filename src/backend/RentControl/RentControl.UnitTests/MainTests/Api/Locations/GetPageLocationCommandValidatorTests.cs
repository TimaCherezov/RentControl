using Main.Api.Features.Locations.GetPage;

namespace RentControl.UnitTests.MainTests.Api.Locations;

public class GetPageLocationCommandValidatorTests
{
    private readonly GetPageLocationCommandValidator _validator = new();

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(100)]
    public void Validate_WhenPageSizeIsWithinBounds_Succeeds(int pageSize)
    {
        var command = new GetPageLocationCommand(1, pageSize);

        var result = _validator.Validate(command);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_WhenPageSizeIsOutOfBounds_IsInvalid(int pageSize)
    {
        var command = new GetPageLocationCommand(1, pageSize);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenPageNumberIsZero_IsInvalid()
    {
        var command = new GetPageLocationCommand(0, 20);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }
}
