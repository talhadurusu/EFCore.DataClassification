using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Tests.Metadata;

/// <summary>
/// Attributes that an organization derives from [DataClassification] for its own labels.
/// </summary>
public class CustomAttributeTests {
    [Theory]
    [InlineData("Name", "Acme Restricted", "Customer", "High")]
    [InlineData("Phone", "Acme Restricted", "Contact", "High")]
    [InlineData("Budget", "Acme Internal", "Finance", "Low")]
    public void DerivedAttribute_WritesTheValuesOfTheOrganization(
        string propertyName, string label, string informationType, string rank) {
        var model = TestModel.Build(mb => mb.Entity<Customer>());

        var property = model.FindEntityType(typeof(Customer))!.FindProperty(propertyName)!;

        Assert.Equal(label, property.FindAnnotation(DataClassificationConstants.Label)?.Value?.ToString());
        Assert.Equal(informationType, property.FindAnnotation(DataClassificationConstants.InformationType)?.Value?.ToString());
        Assert.Equal(rank, property.FindAnnotation(DataClassificationConstants.Rank)?.Value?.ToString());
    }

    [Fact]
    public void DerivedAttribute_IsValidatedLikeTheBaseAttribute() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<TooLong>()));

        Assert.Contains("TooLong.Value", exception.Message);
        Assert.Contains("too long", exception.Message);
    }

    [Fact]
    public void TwoClassificationAttributes_AreRejected_NamingThePropertyAndBoth() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<Conflicting>()));

        Assert.Contains("Conflicting.Value", exception.Message);
        Assert.Contains("[AcmeInternal] and [AcmeRestricted]", exception.Message);
        Assert.Equal("Value", exception.Property?.Name);
    }

    [Fact]
    public void BaseAndDerivedAttribute_OnAComplexProperty_AreRejected() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<Holder>().ComplexProperty(h => h.Inner)));

        Assert.Contains("Holder.Inner.Value", exception.Message);
        Assert.Contains("[AcmeInternal] and [DataClassification]", exception.Message);
    }

    private sealed class AcmeRestrictedAttribute(string informationType)
        : DataClassificationAttribute("Acme Restricted", informationType, SensitivityRank.High);

    private sealed class AcmeInternalAttribute(string informationType)
        : DataClassificationAttribute("Acme Internal", informationType, SensitivityRank.Low);

    private class Customer {
        public int Id { get; set; }
        [AcmeRestricted("Customer")] public string Name { get; set; } = "";
        [AcmeRestricted("Contact")] public string Phone { get; set; } = "";
        [AcmeInternal("Finance")] public decimal Budget { get; set; }
    }

    private class TooLong {
        public int Id { get; set; }
        [AcmeInternal("123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789")]
        public string Value { get; set; } = "";
    }

    private class Conflicting {
        public int Id { get; set; }
        [AcmeRestricted("a"), AcmeInternal("b")] public string Value { get; set; } = "";
    }

    private class Holder {
        public int Id { get; set; }
        public Inner Inner { get; set; } = new();
    }

    private class Inner {
        [AcmeInternal("a"), DataClassification("b", "c", SensitivityRank.Low)]
        public string Value { get; set; } = "";
    }
}
