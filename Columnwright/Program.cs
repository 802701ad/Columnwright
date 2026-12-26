namespace Columnwright
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            ApplicationConfiguration.Initialize();
            Application.Run(args is [MainForm.RecoverArgument, var copy] ? new MainForm(recover: copy) : new MainForm(args.Length > 0 ? args[0] : null));
        }
    }
}