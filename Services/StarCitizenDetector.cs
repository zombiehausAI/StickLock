namespace StickLock.Services;

public class StarCitizenDetector : IStarCitizenDetector {
    public bool IsGameRunning() => GameProcess.IsRunning("StarCitizen");
}
