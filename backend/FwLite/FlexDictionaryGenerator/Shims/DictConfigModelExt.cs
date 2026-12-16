using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Iptc;
using MetadataExtractor.Formats.Xmp;

namespace SIL.FieldWorks.XWorks
{
	/// <summary>
	/// Stand-in for FieldWorks Src/xWorks/DictConfigModelExt.cs, which the configurations name for a picture's
	/// "Creator" and "Copyright &amp; License" fields. FLEx reads them with libpalaso's ClearShare, which lives in
	/// a Windows Forms assembly. This reads the same embedded metadata (XMP, then EXIF and IPTC) directly.
	/// The wording of the licence can differ from FLEx's: FLEx prints ClearShare's short form.
	/// </summary>
	internal static class DictConfigModelExt
	{
		public static string Creator(this SIL.LCModel.ICmPicture picture)
		{
			var metadata = PictureMetadata.Read(picture.PictureFileRA?.AbsoluteInternalPath);
			return string.IsNullOrEmpty(metadata.Creator) ? null : metadata.Creator;
		}

		public static string CopyrightAndLicense(this SIL.LCModel.ICmPicture picture)
		{
			var metadata = PictureMetadata.Read(picture.PictureFileRA?.AbsoluteInternalPath);
			var parts = new[] { metadata.Copyright, metadata.License }.Where(text => !string.IsNullOrEmpty(text)).ToArray();
			return parts.Length == 0 ? null : SecurityElement.Escape(string.Join(", ", parts));
		}
	}

	internal struct PictureMetadata
	{
		public string Creator;
		public string Copyright;
		public string License;

		public static PictureMetadata Read(string path)
		{
			var result = new PictureMetadata();
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
				return result;
			try
			{
				var directories = ImageMetadataReader.ReadMetadata(path);
				foreach (var xmp in directories.OfType<XmpDirectory>())
				{
					foreach (var property in xmp.GetXmpProperties())
					{
						var key = property.Key ?? string.Empty;
						if (result.Creator == null && key.StartsWith("dc:creator[")) result.Creator = property.Value;
						else if (result.Copyright == null && key.StartsWith("dc:rights[")) result.Copyright = property.Value;
						else if (result.License == null && (key == "cc:license" || key == "xmpRights:WebStatement")) result.License = ShortLicense(property.Value);
					}
				}
				result.Creator = result.Creator
					?? directories.OfType<ExifIfd0Directory>().Select(d => d.GetString(ExifDirectoryBase.TagArtist)).FirstOrDefault(v => !string.IsNullOrEmpty(v))
					?? directories.OfType<IptcDirectory>().Select(d => d.GetString(IptcDirectory.TagByLine)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
				result.Copyright = result.Copyright
					?? directories.OfType<ExifIfd0Directory>().Select(d => d.GetString(ExifDirectoryBase.TagCopyright)).FirstOrDefault(v => !string.IsNullOrEmpty(v))
					?? directories.OfType<IptcDirectory>().Select(d => d.GetString(IptcDirectory.TagCopyrightNotice)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
			}
			catch (Exception)
			{
				// A picture whose metadata cannot be read is shown without a credit, as in FLEx.
			}
			return result;
		}

		/// <summary>"https://creativecommons.org/licenses/by-sa/4.0/" becomes "CC BY-SA 4.0".</summary>
		private static string ShortLicense(string url)
		{
			if (string.IsNullOrEmpty(url))
				return null;
			var match = Regex.Match(url, @"creativecommons\.org/licenses/([a-z-]+)/([0-9.]+)", RegexOptions.IgnoreCase);
			return match.Success ? $"CC {match.Groups[1].Value.ToUpperInvariant()} {match.Groups[2].Value}" : url;
		}
	}
}
