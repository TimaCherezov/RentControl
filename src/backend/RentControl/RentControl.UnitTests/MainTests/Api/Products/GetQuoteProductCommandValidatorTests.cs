using Main.Api.Features.Bookings;
using Main.Api.Features.Products.GetQuote;
using Microsoft.Extensions.Options;

namespace RentControl.UnitTests.MainTests.Api.Products;

public class GetQuoteProductCommandValidatorTests
{
    private static readonly DateTimeOffset Tomorrow = DateTimeOffset.UtcNow.AddDays(1);
    private static readonly DateTimeOffset DayAfterTomorrow = Tomorrow.AddDays(1);

    private readonly GetQuoteProductCommandValidator _validator = new(
        Options.Create(new BookingOptions { MaxBookingDuration = TimeSpan.FromDays(1) }));

    [Fact]
    public void Validate_WhenIdIsEmpty_IsInvalid()
    {
        var command = new GetQuoteProductCommand(Guid.Empty, Tomorrow, DayAfterTomorrow);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenStartAtIsInPast_IsInvalid()
    {
        var command = new GetQuoteProductCommand(
            Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(-1), Tomorrow);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenEndAtIsBeforeOrEqualStartAt_IsInvalid()
    {
        var command = new GetQuoteProductCommand(
            Guid.NewGuid(), DayAfterTomorrow, Tomorrow);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenDurationExceedsMaxBookingDuration_IsInvalid()
    {
        var command = new GetQuoteProductCommand(
            Guid.NewGuid(), Tomorrow, Tomorrow.AddDays(3));

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenCommandIsValid_Succeeds()
    {
        var command = new GetQuoteProductCommand(
            Guid.NewGuid(), Tomorrow, Tomorrow.AddHours(2));

        var result = _validator.Validate(command);

        Assert.True(result.IsValid);
    }
}
