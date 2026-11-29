using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace beampdf
{
    public partial class MainWindowViewModel(MainWindow wnd) : ObservableObject
    {
        [ObservableProperty]
        public partial bool LaserPointerEnabled { get; set; } = false;

        [ObservableProperty]
        public partial bool Pen1Selected { get; set; } = true;

        [ObservableProperty]
        public partial bool Pen2Selected { get; set; } = false;

        [ObservableProperty]
        public partial bool Pen3Selected { get; set; } = false;

        [ObservableProperty]
        public partial bool Pen4Selected { get; set; } = false;

        [ObservableProperty]
        public partial bool PenLaserSelected { get; set; } = false;

        public int SelectedPen =>
            Pen1Selected ? 0
            : Pen2Selected ? 1
            : Pen3Selected ? 2
            : Pen4Selected ? 3
            : 4;

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            wnd.OnPenSelected();
        }
    }
}
