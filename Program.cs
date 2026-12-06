using System;
using System.Windows.Forms;

namespace MilkFrog
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var context = new PetAppContext())
            {
                Application.Run(context);
            }
        }
    }
}
