using System.Runtime.CompilerServices;

// Exposes internal members (e.g. AccountManager.DeleteInOrderAsync) to the edit-mode test assembly.
[assembly: InternalsVisibleTo("MyUnityPackage.Requests.EditorTests")]
