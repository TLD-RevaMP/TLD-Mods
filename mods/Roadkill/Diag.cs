namespace Roadkill
{
    /// Counters for tests and bug reports (read by a test plugin or the bridge: `get Roadkill.Diag.Json`... as a method).
    public static class Diag
    {
        public static string Json() =>
            "{\"version\":\"" + Plugin.Version + "\",\"touches\":" + Hits.Touches + ",\"kills\":" + Hits.Kills + ",\"roadkills\":" + Hits.Roadkills +
            ",\"workers\":" + Hits.Workers + ",\"players\":" + Hits.Players + ",\"tooSlow\":" + Hits.TooSlow +
            ",\"splats\":" + Splats.Count + ",\"splatsMade\":" + Splats.Made + ",\"washed\":" + Splats.Washed + ",\"dropped\":" + Splats.Dropped +
            ",\"bodies\":" + Bodies.ByBody.Count + ",\"bled\":" + Bodies.Bled + ",\"bodiesRestored\":" + Bodies.Restored +
            ",\"stains\":" + Stains.All.Count + ",\"stainsShown\":" + Stains.ShownCount + ",\"stainsAdded\":" + Stains.Added + ",\"stainsMerged\":" + Stains.Merged +
            ",\"stainFilesRead\":" + Stains.FilesRead + ",\"stainFilesWritten\":" + Stains.FilesWritten +
            ",\"dataWritten\":" + Data.Written + ",\"dataRead\":" + Data.Read +
            ",\"sent\":" + Net.Sent + ",\"received\":" + Net.Received + ",\"netDropped\":" + Net.Dropped +
            ",\"bakes\":" + Shade.Bakes + ",\"decals\":" + Decal.Made + ",\"decalsMissed\":" + Decal.Missed + ",\"session\":" + (Revamp.InSession ? "true" : "false") + ",\"host\":" + (Revamp.IsHost ? "true" : "false") + "}";
    }
}
