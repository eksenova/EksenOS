using System.Text.Json.Nodes;
using Eksen.SmartEnums.OpenApi;
using Eksen.SmartEnums.OpenApi.Tests.Fakes;
using Eksen.TestBase;
using Microsoft.OpenApi;
using Shouldly;

namespace Eksen.SmartEnums.OpenApi.Tests;

public class SmartEnumSchemaTransformerTests : EksenUnitTestBase
{
    [Fact]
    public void ProcessSchema_Should_Set_String_Type_For_Enumeration()
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(TestColor));

        // Assert
        schema.Type.ShouldBe(JsonSchemaType.String);
    }

    [Fact]
    public void ProcessSchema_Should_Report_IsNullable_False_For_Non_Nullable()
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(
            schema, typeof(TestColor),
            out var isNullable, out _, out _);

        // Assert
        isNullable.ShouldBeFalse();
    }

    [Fact]
    public void ProcessSchema_Should_Populate_Enum_Values()
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(TestColor));

        // Assert
        schema.Enum.ShouldNotBeNull();
        schema.Enum.Count.ShouldBe(3);
    }

    [Fact]
    public void ProcessSchema_Should_Set_Array_Type_For_Collection()
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(
            schema, typeof(List<TestColor>),
            out _, out var isCollection, out _);

        // Assert
        isCollection.ShouldBeTrue();
        schema.Type.ShouldBe(JsonSchemaType.Array);
        schema.Items.ShouldNotBeNull();
    }

    [Fact]
    public void ProcessSchema_Should_Not_Modify_Non_Enumeration_Type()
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(string));

        // Assert
        schema.Type.ShouldBeNull();
        schema.Enum.ShouldBeNull();
    }

    [Fact]
    public void ProcessSchema_Should_Handle_Nested_Enumeration_Properties()
    {
        // Arrange
        var colorSchema = new OpenApiSchema();
        var nameSchema = new OpenApiSchema();
        var schema = new OpenApiSchema
        {
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["Color"] = colorSchema,
                ["Name"] = nameSchema
            }
        };

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(ModelWithEnum));

        // Assert
        colorSchema.Type.ShouldNotBeNull();
        (colorSchema.Type!.Value & JsonSchemaType.String).ShouldBe(JsonSchemaType.String);
    }

    [Fact]
    public void ProcessSchema_Should_Keep_A_Narrowed_Discriminator_Enum()
    {
        // Arrange
        var schema = new OpenApiSchema
        {
            Enum = new List<JsonNode> { JsonValue.Create(nameof(TestColor.Red))! }
        };

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(TestColor));

        // Assert
        schema.Enum!.Count.ShouldBe(1);
        schema.Enum[0]!.GetValue<string>().ShouldBe(nameof(TestColor.Red));
    }

    [Fact]
    public void ProcessSchema_Should_Replace_An_Enum_Carrying_Unknown_Codes()
    {
        // Arrange
        var schema = new OpenApiSchema
        {
            Enum = new List<JsonNode> { JsonValue.Create(value: "Yellow")! }
        };

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(TestColor));

        // Assert
        schema.Enum!
            .Select(x => x!.GetValue<string>())
            .ShouldBe(TestColor.GetValues().Select(x => x.Code).ToList(), ignoreOrder: true);
    }

    [Theory]
    [InlineData(nameof(PaintDto.Primary), false)]
    [InlineData(nameof(PaintDto.Accent), true)]
    public void ProcessSchema_Should_Follow_The_Nullable_Annotation_Of_A_Reference_Member(string memberName, bool expectNull)
    {
        // Arrange
        var schema = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(PaintDto).GetProperty(memberName)!);

        // Assert
        schema.Type.ShouldBe(expectNull ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String);
    }

    [Fact]
    public void ProcessSchema_Should_Mark_Nullable_Elements_And_Nullable_Collections_Apart()
    {
        // Arrange
        var layers = new OpenApiSchema();
        var palette = new OpenApiSchema();

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(layers, typeof(PaintDto).GetProperty(nameof(PaintDto.Layers))!);
        SmartEnumSchemaTransformer.ProcessSchema(palette, typeof(PaintDto).GetProperty(nameof(PaintDto.Palette))!);

        // Assert
        layers.Type.ShouldBe(JsonSchemaType.Array);
        ((OpenApiSchema)layers.Items!).Type.ShouldBe(JsonSchemaType.String | JsonSchemaType.Null);
        palette.Type.ShouldBe(JsonSchemaType.Array | JsonSchemaType.Null);
        ((OpenApiSchema)palette.Items!).Type.ShouldBe(JsonSchemaType.String);
    }

    [Fact]
    public void ProcessSchema_Should_Resolve_Every_Nested_Property_On_Its_Own_Declaring_Type()
    {
        // Arrange
        var name = new OpenApiSchema();
        var primary = new OpenApiSchema();
        var accent = new OpenApiSchema();
        var schema = new OpenApiSchema
        {
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [nameof(PaintDto.Name)] = name,
                [nameof(PaintDto.Primary)] = primary,
                [nameof(PaintDto.Accent)] = accent
            }
        };

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(PaintDto));

        // Assert
        name.Type.ShouldBeNull();
        primary.Type.ShouldBe(JsonSchemaType.String);
        accent.Type.ShouldBe(JsonSchemaType.String | JsonSchemaType.Null);
    }

    [Fact]
    public void ProcessSchema_Should_Keep_The_Null_Type_The_Generator_Already_Set()
    {
        // Arrange
        var schema = new OpenApiSchema { Type = JsonSchemaType.Null | JsonSchemaType.String };

        // Act
        SmartEnumSchemaTransformer.ProcessSchema(schema, typeof(TestColor));

        // Assert
        schema.Type.ShouldBe(JsonSchemaType.String | JsonSchemaType.Null);
    }
}
