namespace StickLock.Services;

/// <summary>Registers or removes "launch StickLock when the user logs in".</summary>
public interface IStartupRegistration {
    void Apply(bool enable);
}
