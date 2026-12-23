using TradosAIMonitor.Resources;

namespace TradosAIMonitor.Updates
{
    public static class UpdateText
    {
        /// <summary>
        /// What went wrong, in the user's language.
        /// </summary>
        public static string Of(UpdateException ex)
        {
            return ex.Problem switch
            {
                UpdateProblem.Connection => Strings.Update_ErrorConnection,
                UpdateProblem.NotGenuine => Strings.Update_ErrorNotGenuine,
                UpdateProblem.File => string.Format(Strings.Update_ErrorFile, ex.Message),
                _ => Strings.Update_ErrorAnswer
            };
        }
    }
}
