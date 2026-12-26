using Dinah.Core.WindowsDesktop.Drawing;
using LibationFileManager;
using System.Drawing;
using System.Windows.Forms;

namespace LibationWinForms;

internal static class WinFormsUtil
{
	private const float BaseDpi = 96;

	private static Bitmap? defaultImage;
	public static Image TryLoadImageOrDefault(byte[]? picture, PictureSize defaultSize = PictureSize.Native)
	{
		if (picture?.Length is null or 0)
			return getDefaultImage();

		try
		{
			var image = ImageReader.ToImage(picture);
			if (defaultSize is PictureSize.Native || (int)defaultSize <= 0)
				return image;

			var targetSize = (int)defaultSize;
			if (image.Width <= targetSize && image.Height <= targetSize)
				return image;

			using (image)
				return ResizeImage(image, targetSize);
		}
		catch
		{
			return getDefaultImage();
		}

		Image getDefaultImage()
		{
			if (defaultImage is null)
			{
				using var ms = new System.IO.MemoryStream(PictureStorage.GetDefaultImage(defaultSize));
				defaultImage = new Bitmap(ms);
			}
			return defaultImage;
		}
	}

	private static Bitmap ResizeImage(Image image, int targetSize)
	{
		var scale = Math.Min((double)targetSize / image.Width, (double)targetSize / image.Height);
		var width = Math.Max(1, (int)Math.Round(image.Width * scale));
		var height = Math.Max(1, (int)Math.Round(image.Height * scale));

		var resized = new Bitmap(width, height);
		try
		{
			using var graphics = Graphics.FromImage(resized);
			graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
			graphics.DrawImage(image, 0, 0, width, height);
			return resized;
		}
		catch
		{
			resized.Dispose();
			throw;
		}
	}

	public static int DpiScale(this Control control, int value, float additionalScaleFactor = 1)
		=> (int)float.Round(control.DeviceDpi / BaseDpi * value * additionalScaleFactor);

	public static int DpiUnscale(this Control control, int value)
		=> (int)float.Round(BaseDpi / control.DeviceDpi * value);

	public static float ScaleX(this Graphics control, float value)
		=> control.DpiX / BaseDpi * value;
	public static float ScaleY(this Graphics control, float value)
		=> control.DpiY / BaseDpi * value;
}
