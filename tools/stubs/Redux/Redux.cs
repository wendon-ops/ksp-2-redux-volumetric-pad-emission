// Reference stub: only the base class the mod derives from. Real one lives in the game's Ksp2Redux.dll.
namespace SpaceWarp2.API.Mods
{
    public abstract class GeneralMod
    {
        public virtual void OnPreInitialized() { }
        public virtual void OnInitialized() { }
        public virtual void OnPostInitialized() { }
        public bool Enabled { get; }
    }
}
