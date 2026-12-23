using System;

namespace TradosAIMonitor.Updates
{
    /// <summary>
    /// What went wrong, as far as the user can do something about it. The details are for the log.
    /// </summary>
    public enum UpdateProblem
    {
        Connection,
        Answer,
        NotGenuine,
        File
    }

    public sealed class UpdateException : Exception
    {
        public UpdateException(UpdateProblem problem, string details, Exception? cause = null) : base(details, cause)
        {
            Problem = problem;
        }

        public UpdateProblem Problem { get; }
    }
}
