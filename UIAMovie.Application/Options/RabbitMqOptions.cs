namespace UIAMovie.Application.Options;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Uri { get; set; } = string.Empty;
}
