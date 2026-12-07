using Main.Api.Features.Products.GetPage;

namespace RentControl.UnitTests.MainTests.Api.Products;

public class GetPageProductCommandValidatorTests
{
    private readonly GetPageProductCommandValidator _validator = new();

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(100)]
    public void Validate_WhenPageSizeIsWithinBounds_Succeeds(int pageSize)
    {
        var command = new GetPageProductCommand(1, pageSize);

        var result = _validator.Validate(command);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_WhenPageSizeIsOutOfBounds_IsInvalid(int pageSize)
    {
        var command = new GetPageProductCommand(1, pageSize);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_WhenPageNumberIsZero_IsInvalid()
    {
        var command = new GetPageProductCommand(0, 20);

        var result = _validator.Validate(command);

        Assert.False(result.IsValid);
    }
}
