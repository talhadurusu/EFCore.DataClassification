using EFCore.DataClassification.Annotations;
using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Exceptions;
using EFCore.DataClassification.Models;
using Microsoft.EntityFrameworkCore;

namespace EFCore.DataClassification.Tests.Metadata;

public class PresetAttributeTests {
    [Theory]
    [InlineData("Name", "Confidential - GDPR", "Personal Data", "Medium")]
    [InlineData("Account", "Confidential", "Financial", "High")]
    [InlineData("Diagnosis", "Highly Confidential - GDPR", "Health", "High")]
    [InlineData("Secret", "Highly Confidential", "Credentials", "Critical")]
    [InlineData("BirthDay", "Confidential - GDPR", "Date Of Birth", "Medium")]
    [InlineData("Card", "Confidential", "Credit Card", "Critical")]
    public void Preset_WritesItsDocumentedValues(string propertyName, string label, string informationType, string rank) {
        var model = TestModel.Build(mb => mb.Entity<Preset>());

        var property = model.FindEntityType(typeof(Preset))!.FindProperty(propertyName)!;

        Assert.Equal(label, property.FindAnnotation(DataClassificationConstants.Label)?.Value?.ToString());
        Assert.Equal(informationType, property.FindAnnotation(DataClassificationConstants.InformationType)?.Value?.ToString());
        Assert.Equal(rank, property.FindAnnotation(DataClassificationConstants.Rank)?.Value?.ToString());
    }

    [Fact]
    public void TwoClassificationAttributes_AreRejected_NamingThePropertyAndBoth() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<Conflicting>()));

        Assert.Contains("Conflicting.Value", exception.Message);
        Assert.Contains("[Financial] and [Pii]", exception.Message);
        Assert.Equal("Value", exception.Property?.Name);
    }

    [Fact]
    public void BaseAndPresetAttribute_OnAComplexProperty_AreRejected() {
        var exception = Assert.Throws<DataClassificationException>(
            () => TestModel.Build(mb => mb.Entity<Holder>().ComplexProperty(h => h.Inner)));

        Assert.Contains("Holder.Inner.Value", exception.Message);
        Assert.Contains("[DataClassification] and [Health]", exception.Message);
    }

    private class Preset {
        public int Id { get; set; }
        [Pii] public string Name { get; set; } = "";
        [Financial] public string Account { get; set; } = "";
        [Health] public string Diagnosis { get; set; } = "";
        [Credentials] public string Secret { get; set; } = "";
        [Pii("Date Of Birth")] public DateTime BirthDay { get; set; }
        [Financial("Credit Card", SensitivityRank.Critical)] public string Card { get; set; } = "";
    }

    private class Conflicting {
        public int Id { get; set; }
        [Pii, Financial] public string Value { get; set; } = "";
    }

    private class Holder {
        public int Id { get; set; }
        public Inner Inner { get; set; } = new();
    }

    private class Inner {
        [Health, DataClassification("a", "b", SensitivityRank.Low)]
        public string Value { get; set; } = "";
    }
}
