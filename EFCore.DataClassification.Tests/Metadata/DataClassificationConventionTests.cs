using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFCore.DataClassification.Tests.Metadata;

/// <summary>
/// Discovery of [DataClassification] attributes while the model is finalized.
/// </summary>
public class DataClassificationConventionTests {
    [Fact]
    public void Attribute_IsApplied_WithoutCallingUseDataClassification() {
        var model = TestModel.Build(mb => mb.Entity<Customer>());

        AssertClassification(model, typeof(Customer), "Email", "Contact", "Email Address", "High");
    }

    [Fact]
    public void Attribute_IsApplied_ToEntityConfiguredAfterUseDataClassification() {
        var model = TestModel.Build(mb => {
            mb.UseDataClassification();
            mb.Entity<Customer>();
        });

        AssertClassification(model, typeof(Customer), "Email", "Contact", "Email Address", "High");
    }

    [Fact]
    public void Attribute_IsApplied_ToOwnedEntity() {
        var model = TestModel.Build(mb => mb.Entity<Order>().OwnsOne(o => o.Buyer));

        var property = model.GetEntityTypes().Single(e => e.ClrType == typeof(Customer)).FindProperty("Email")!;
        Assert.Equal("Contact", property.FindAnnotation(DataClassificationConstants.Label)?.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fluent_WinsOverAttribute_WhateverTheOrder(bool fluentFirst) {
        var model = TestModel.Build(mb => {
            mb.Entity<Customer>();
            mb.Entity<Customer>();
            if (!fluentFirst)
                mb.UseDataClassification();
            mb.Entity<Customer>().Property(c => c.Email)
                .HasDataClassification("Secret", "Login", SensitivityRank.Critical);
            if (fluentFirst)
                mb.UseDataClassification();
        });

        AssertClassification(model, typeof(Customer), "Email", "Secret", "Login", "Critical");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartialFluentClassification_DoesNotReceiveAttributeParts(bool callUseDataClassificationFirst) {
        var model = TestModel.Build(mb => {
            mb.Entity<Customer>();
            if (callUseDataClassificationFirst)
                mb.UseDataClassification();
            mb.Entity<Customer>().Property(c => c.Email)
                .HasAnnotation(DataClassificationConstants.Label, "Secret");
        });

        var property = model.FindEntityType(typeof(Customer))!.FindProperty("Email")!;
        Assert.Equal("Secret", property.FindAnnotation(DataClassificationConstants.Label)?.Value);
        Assert.Null(property.FindAnnotation(DataClassificationConstants.InformationType));
        Assert.Null(property.FindAnnotation(DataClassificationConstants.Rank));
    }

    [Fact]
    public void FieldAndShadowProperties_DoNotStopTheScan() {
        var model = TestModel.Build(mb => {
            mb.Entity<WithField>().Property<string>("_code");
            mb.Entity<WithField>().Property<string>("Shadow");
            mb.UseDataClassification();
        });

        var entity = model.FindEntityType(typeof(WithField))!;
        Assert.Null(entity.FindProperty("_code")!.FindAnnotation(DataClassificationConstants.Label));
        Assert.Null(entity.FindProperty("Shadow")!.FindAnnotation(DataClassificationConstants.Label));
        Assert.Equal("Label", entity.FindProperty("Value")!.FindAnnotation(DataClassificationConstants.Label)?.Value);
    }

    private static void AssertClassification(
        IModel model, Type entity, string propertyName, string label, string informationType, string rank) {
        var property = model.FindEntityType(entity)!.FindProperty(propertyName)!;

        Assert.Equal(label, property.FindAnnotation(DataClassificationConstants.Label)?.Value?.ToString());
        Assert.Equal(informationType, property.FindAnnotation(DataClassificationConstants.InformationType)?.Value?.ToString());
        Assert.Equal(rank, property.FindAnnotation(DataClassificationConstants.Rank)?.Value?.ToString());
    }

    private class Customer {
        public int Id { get; set; }

        [DataClassification("Contact", "Email Address", SensitivityRank.High)]
        public string Email { get; set; } = "";
    }

    private class Order {
        public int Id { get; set; }
        public Customer Buyer { get; set; } = new();
    }

    private class WithField {
#pragma warning disable CS0169
        private string? _code;
#pragma warning restore CS0169
        public int Id { get; set; }

        [DataClassification("Label", "Type", SensitivityRank.Low)]
        public string Value { get; set; } = "";
    }
}
