using System;

namespace Pixeller.AppServices.Canvas;

/// <summary>
/// A reversible canvas edit. Apply executes or redoes the operation from the original state;
/// Revert restores the snapshot captured before the operation executed.
/// The caller owns the operation lifetime and must dispose it when it is no longer needed.
/// </summary>
public interface IReversibleOperation : IDisposable
{
    void Apply();
    void Revert();
}
