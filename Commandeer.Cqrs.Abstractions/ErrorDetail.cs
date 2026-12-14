namespace Commandeer.Cqrs.Abstractions;

/// <summary>
/// One problem inside an <see cref="Error"/>, tied to the field it is about, so that a validation error can list
/// every failing field and a form host can show each message next to its field.
/// </summary>
/// <remarks>
/// Attach details through the factories, for example
/// <c>Error.Validation("Dates are wrong.", new ErrorDetail("from", "must be before to"))</c>; they are part of
/// the error's equality. An empty <see cref="Field"/> means the problem is about the whole request.
/// </remarks>
public sealed record ErrorDetail
{
    private readonly string _field;
    private readonly string _message;

    /// <summary>Creates a detail for <paramref name="field"/>.</summary>
    /// <param name="field">The name of the field the problem is about; empty for the whole request.</param>
    /// <param name="message">What is wrong with it, for the user.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> or <paramref name="message"/> is null.</exception>
    public ErrorDetail(string field, string message)
    {
        _field = field ?? throw new ArgumentNullException(nameof(field));
        _message = message ?? throw new ArgumentNullException(nameof(message));
    }

    /// <summary>The name of the field the problem is about, such as a request parameter; empty for the whole request.</summary>
    /// <exception cref="ArgumentNullException">The value set is null.</exception>
    public string Field
    {
        get => _field;
        init => _field = value ?? throw new ArgumentNullException(nameof(Field));
    }

    /// <summary>What is wrong with the field, shown to the user as is.</summary>
    /// <exception cref="ArgumentNullException">The value set is null.</exception>
    public string Message
    {
        get => _message;
        init => _message = value ?? throw new ArgumentNullException(nameof(Message));
    }

    /// <summary>Splits the detail into its field and message.</summary>
    /// <param name="field">Receives <see cref="Field"/>.</param>
    /// <param name="message">Receives <see cref="Message"/>.</param>
    public void Deconstruct(out string field, out string message)
    {
        field = Field;
        message = Message;
    }

    /// <summary>Formats the detail as <c>Field: Message</c>, or just the message when <see cref="Field"/> is empty.</summary>
    /// <returns>The field and message, as <see cref="Error.ToString"/> lists them.</returns>
    public override string ToString() => Field.Length == 0 ? Message : $"{Field}: {Message}";
}
