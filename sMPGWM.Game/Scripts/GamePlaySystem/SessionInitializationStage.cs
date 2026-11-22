namespace sMPGWM.Scripts.GamePlaySystem;

internal enum SessionInitializationStage
{
    Created,
    PreparingDefinitions,
    DefinitionsReady,
    PreparingAsteroidAssets,
    AsteroidAssetsReady,
    Constructing,
    AwaitingSynchronization,
    Binding,
    Ready,
    Stopped
}
