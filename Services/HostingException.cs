namespace BranchFox.Services;

public sealed class HostingException : Exception
{
    public HostingException(string message, Exception? inner = null) : base(message, inner) { }
}
