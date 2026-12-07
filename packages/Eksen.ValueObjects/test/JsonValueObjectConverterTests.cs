using System.Text.Json;
using Eksen.ValueObjects.Finance;
using Shouldly;

namespace Eksen.ValueObjects.Tests;

public class JsonValueObjectConverterTests
{
    [Fact]
    public void Decimal_value_object_round_trips_with_only_the_value_object_converter_registered()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new JsonValueObjectConverter());

        var json = JsonSerializer.Serialize(new Holder(MoneyAmount.Create(1250.75m)), options);
        var holder = JsonSerializer.Deserialize<Holder>(json, options)!;

        json.ShouldBe("{\"Amount\":1250.75}");
        holder.Amount.Value.ShouldBe(1250.75m);
    }

    [Fact]
    public void Type_converter_returns_text_when_text_is_asked_for()
    {
        var converter = new ValueObjectTypeConverter<MoneyAmount, decimal>();

        var text = converter.ConvertTo(null, System.Globalization.CultureInfo.InvariantCulture, MoneyAmount.Create(1250.75m), typeof(string));
        var raw = converter.ConvertTo(null, System.Globalization.CultureInfo.InvariantCulture, MoneyAmount.Create(1250.75m), typeof(decimal));

        text.ShouldBe("1250.75");
        raw.ShouldBe(1250.75m);
    }

    [Fact]
    public void Contract_with_a_value_object_serializes_through_the_configured_options()
    {
        var valueObjectOptions = new EksenValueObjectOptions();
        valueObjectOptions.AddAssembly(typeof(MoneyAmount).Assembly);
        var options = new JsonSerializerOptions();
        valueObjectOptions.ConfigureJsonOptions(options);

        var json = JsonSerializer.Serialize(new Holder(MoneyAmount.Create(99.9m)), options);
        var holder = JsonSerializer.Deserialize<Holder>(json, options)!;

        json.ShouldBe("{\"Amount\":99.9}");
        holder.Amount.ShouldBe(MoneyAmount.Create(99.9m));
    }

    private sealed record Holder(MoneyAmount Amount);
}
