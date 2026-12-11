namespace MuPDF.NET.Cookbook.Common;

public static class RecipePaths
{
    public static string SolutionRoot()
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 12 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "MuPDF.NET.Cookbook.sln")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new InvalidOperationException("Could not find MuPDF.NET.Cookbook.sln");
    }

    public static string OutputDir(string recipeFolder)
    {
        string dir = Path.Combine(SolutionRoot(), "Output", recipeFolder);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string OutputFile(string recipeFolder, string fileName) =>
        Path.Combine(OutputDir(recipeFolder), fileName);

    public static string RecipeFile(string recipeFolder, string fileName) =>
        Path.Combine(SolutionRoot(), "recipes", recipeFolder, fileName);
}
