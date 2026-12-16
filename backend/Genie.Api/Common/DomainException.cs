namespace Genie.Api.Common;

public class DomainException : Exception
{
    public int Status { get; }
    public DomainException(string message, int status = 400) : base(message) => Status = status;
}
