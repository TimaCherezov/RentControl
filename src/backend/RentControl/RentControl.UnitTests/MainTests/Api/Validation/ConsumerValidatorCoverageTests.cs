using FluentValidation;
using Main.Api.Features.Auth.Register;
using MassTransit;

namespace RentControl.UnitTests.MainTests.Api.Validation;

public class ConsumerValidatorCoverageTests
{
    [Fact]
    public void EveryCommandConsumer_HasRegisteredValidator()
    {
        var apiAssembly = typeof(RegisterUserValidator).Assembly;

        var validatorMessageTypes = apiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface)
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        var commandMessageTypes = apiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface)
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IConsumer<>))
            .Select(i => i.GetGenericArguments()[0])
            .Where(m => m.Name.EndsWith("Command", StringComparison.Ordinal))
            .Distinct()
            .ToList();

        var missingValidators = commandMessageTypes
            .Where(m => !validatorMessageTypes.Contains(m))
            .Select(m => m.FullName ?? m.Name)
            .ToList();

        Assert.Empty(missingValidators);
    }
}
