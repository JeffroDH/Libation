using Dinah.Core.Threading;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace LibationUiBase;

/// <summary>
/// ReactiveObject is the base object for ViewModel classes, and it implements INotifyPropertyChanging
/// and INotifyPropertyChanged. Additionally
/// object changes.
/// </summary>
public class ReactiveObject : SynchronizeInvoker, INotifyPropertyChanged, INotifyPropertyChanging
{
	// see also notes in Libation/Source/_ARCHITECTURE NOTES.txt :: MVVM
	public event PropertyChangedEventHandler? PropertyChanged;
	public event PropertyChangingEventHandler? PropertyChanging;

	public void RaisePropertyChanging(PropertyChangingEventArgs args) => Invoke(() => PropertyChanging?.Invoke(this, args));
	public void RaisePropertyChanged(PropertyChangedEventArgs args) => Invoke(() => PropertyChanged?.Invoke(this, args));

	// Most rows of a large grid are never shown, so nothing listens to them. Going through the UI thread anyway was
	// most of the cost of creating and updating them.
	public void RaisePropertyChanging(string propertyName)
	{
		if (PropertyChanging is not null)
			RaisePropertyChanging(new PropertyChangingEventArgs(propertyName));
	}

	public void RaisePropertyChanged(string propertyName)
	{
		if (PropertyChanged is not null)
			RaisePropertyChanged(new PropertyChangedEventArgs(propertyName));
	}

	public TRet RaiseAndSetIfChanged<TRet>(ref TRet backingField, TRet newValue, [CallerMemberName] string? propertyName = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(propertyName, nameof(propertyName));

		if (!EqualityComparer<TRet>.Default.Equals(backingField, newValue))
		{
			RaisePropertyChanging(propertyName);
			backingField = newValue;
			RaisePropertyChanged(propertyName!);
		}

		return newValue;
	}
}
