using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Extensions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Tests.Metadata;

/// <summary>
/// Invalid values are rejected while the model is built, not only when SQL is generated.
/// </summary>
public class DataClassificationValidationTests {
    public static TheoryData<string, string, SensitivityRank> InvalidValues() => new() {
        { new string('a', 129), "Type", SensitivityRank.Low },
        { "Label", new string('a', 129), SensitivityRank.Low },
        { "Line\nBreak", "Type", SensitivityRank.Low },
        { "Label", "Tab\there", SensitivityRank.Low },
        { "Label", "Type\r\n", SensitivityRank.Low },
        { "Label", "Type", (SensitivityRank)42 }
    };

    [Theory]
    [MemberData(nameof(InvalidValues))]
    public void HasDataClassification_InvalidValue_ThrowsWithProperty(string label, string informationType, SensitivityRank rank) {
        var exception = Assert.Throws<DataClassificationException>(() => TestModel.Build(mb =>
            mb.Entity<Plain>().Property(p => p.Value).HasDataClassification(label, informationType, rank)));

        Assert.Equal("Value", exception.Property?.Name);
    }

    [Fact]
    public void HasDataClassification_MaximumLength_IsAccepted() {
        var label = new string('a', 128);
        var informationType = new string('b', 128);

        var model = TestModel.Build(mb => mb.Entity<Plain>().Property(p => p.Value)
            .HasDataClassification(label, informationType, SensitivityRank.Low));

        var property = model.FindEntityType(typeof(Plain))!.FindProperty(nameof(Plain.Value))!;
        Assert.Equal(label, property.FindAnnotation(DataClassificationConstants.Label)?.Value);
        Assert.Equal(informationType, property.FindAnnotation(DataClassificationConstants.InformationType)?.Value);
    }

    [Fact]
    public void Attribute_ControlCharacter_ThrowsWithProperty() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<NewLineLabel>()));

        Assert.Equal("Value", exception.Property?.Name);
    }

    [Fact]
    public void Attribute_UndefinedRank_ThrowsWithProperty() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<UndefinedRank>()));

        Assert.Equal("Value", exception.Property?.Name);
    }

    private class Plain {
        public int Id { get; set; }
        public string Value { get; set; } = "";
    }

    private class NewLineLabel {
        public int Id { get; set; }

        [DataClassification("Line\nBreak", "Type", SensitivityRank.Low)]
        public string Value { get; set; } = "";
    }

    private class UndefinedRank {
        public int Id { get; set; }

        [DataClassification("Label", "Type", (SensitivityRank)42)]
        public string Value { get; set; } = "";
    }
}
