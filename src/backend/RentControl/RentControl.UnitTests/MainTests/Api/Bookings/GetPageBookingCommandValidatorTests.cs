using Main.Api.Features.Bookings.GetPage;

namespace RentControl.UnitTests.MainTests.Api.Bookings;

public class GetPageBookingCommandValidatorTests
{
    private readonly GetPageBookingCommandValidator _validator = new();

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(100)]
    public void Validate_WhenPageSizeIsWithinBounds_Succeeds(int pageSize)
    {
        var command = new GetPageBookingCommand(1, pageSize, null, Guid.NewGuid());

        var result = _validator.Validate(command);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_WhenPageSizeIsOutOfBounds_IsInvalid(int pageSize)
    {
        var command = new GetPageBookingCommand(1, pageSize, null, Guid.NewGuid());

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenPageNumberIsZero_IsInvalid()
    {
        var command = new GetPageBookingCommand(0, 20, null, Guid.NewGuid());

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }
}
