namespace Kanakkupilla.UI.Services;

/// <summary>Root-owned terminal departure; ordinary navigation never closes app work.</summary>
public interface INavigationRetirement
{
    Task RetireAsync();
}
