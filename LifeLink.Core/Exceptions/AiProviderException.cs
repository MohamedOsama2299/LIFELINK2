namespace LifeLink.Core.Exceptions;

/// <summary>
/// Thrown when the external AI chat provider fails or is not configured.
/// </summary>
public class AiProviderException : Exception
{
    public AiProviderException(string message) : base(message) { }

    public AiProviderException(string message, Exception inner) : base(message, inner) { }
}
