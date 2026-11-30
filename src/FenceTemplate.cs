using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace GlassDesk
{
    [DataContract]
    internal sealed class FenceTemplate
    {
        [DataMember(Name = "version", IsRequired = true)] public int Version { get; private set; }
        [DataMember(Name = "kind", IsRequired = true)] public string Kind { get; private set; }
        [DataMember(Name = "title", IsRequired = true)] public string Title { get; private set; }
        [DataMember(Name = "masks", IsRequired = true)] public string[] Masks { get; private set; }

        internal static FenceTemplate Read(Stream input)
        {
            if (input.Length > 65536) throw new InvalidDataException(Lang.L("Fence template is too large."));
            var value = new DataContractJsonSerializer(typeof(FenceTemplate)).ReadObject(input) as FenceTemplate;
            if (value == null || value.Version != 1 || value.Kind != "fence" || string.IsNullOrWhiteSpace(value.Title)
                || value.Title.Length > 100 || value.Title.Any(char.IsControl) || value.Masks == null || value.Masks.Length > 32)
                throw new InvalidDataException(Lang.L("Invalid fence template. Check version, kind, title and masks."));
            foreach (string mask in value.Masks)
                if (string.IsNullOrWhiteSpace(mask) || mask.Length > 64 || mask.Any(char.IsControl) || mask.IndexOfAny(new[] { '/', '\\', ':', '|', '"', '<', '>' }) >= 0)
                    throw new InvalidDataException(Lang.L("Invalid file name rule in template."));
            value.Title = value.Title.Trim();
            value.Masks = value.Masks.Select(s => s.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return value;
        }
    }
}
