using LaplayaWpf.Pet;

namespace LaplayaWpf
{
    // la.pet module wiring (docs/la-pet.md): singleton
    // overlay created once, hide/show toggle, state
    // survives toggling (irc-shaped). [pet] enabled is
    // the persisted master switch; palette pet.toggle
    // and tray flip it.
    public partial class MainWindow
    {
        private PetWindow? _petWindow;

        private PetWindow EnsurePet()
        {
            if (_petWindow == null)
            {
                _petWindow = new PetWindow(_services);
                _petWindow.Closed +=
                    (_, _) => _petWindow = null;
            }
            return _petWindow;
        }

        public void ShowPetIfEnabled()
        {
            if (!_services.Config.Pet.Enabled) return;
            EnsurePet().ShowPet();
        }

        public void TogglePet()
        {
            var enabled = !_services.Config.Pet.Enabled;
            _ = _services.Ini.SetAsync("pet", "enabled",
                enabled ? "true" : "false");
            var pet = EnsurePet();
            var settings = _services.Config.Pet.Clone();
            settings.Enabled = enabled;
            pet.ApplySettings(settings);
            if (enabled) pet.ShowPet();
            ShowInfo(enabled
                ? "la.pet out" : "la.pet tucked away");
        }

        public void PokePet()
        {
            if (!_services.Config.Pet.Enabled)
            {
                TogglePet();
                return;
            }
            var pet = EnsurePet();
            if (!pet.IsVisible) pet.ShowPet();
            // explicit manual trigger: editor 0
            // does not disable pet.poke
            pet.Poke(manual: true);
        }

        public void RecallPetToy()
        {
            if (!_services.Config.Pet.Enabled)
            {
                TogglePet();
                return;
            }
            var pet = EnsurePet();
            if (!pet.IsVisible) pet.ShowPet();
            pet.RecallToy();
            ShowInfo("la.pet toy recalled");
        }

        // live-apply from RefreshFromConfig: options
        // pane saves land here on every setting change
        public void RefreshPetFromConfig()
        {
            var settings = _services.Config.Pet;
            if (!settings.Enabled)
            {
                _petWindow?.HidePet();
                return;
            }
            EnsurePet().ApplySettings(settings);
            if (_petWindow is { IsVisible: false })
                _petWindow.ShowPet();
        }
    }
}
