using PT2AssetsViewerMG;

// Usage: PT2AssetsViewerMG [--race TFH] [--set 123] [--root <game folder or its Data folder>; saved for next runs] [--seq standA] [--yaw deg] [--shot out.png]
var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (int i = 0; i < args.Length; i++) if (args[i].StartsWith("--")) o[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "1";
using var game = new ViewerGame(o);
game.Run();
