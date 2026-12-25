using System.Text.Json.Serialization;
using MiniLcm.Attributes;
using MiniLcm.Media;
using MiniLcm.Models.Lcm;

namespace MiniLcm.Models;

public class Picture : IOrderable
{
    public virtual Guid Id { get; set; } // Will correspond to the CmPicture.Guid property in liblcm
    [MiniLcmInternal]
    public double Order { get; set; }
    public virtual MediaUri MediaUri { get; set; }
    public virtual RichMultiString Caption { get; set; } = [];
    /// <summary>Null, except in a project that liblcm opens straight from CRDT, see <see cref="Sense.Details"/>.</summary>
    [MiniLcmInternal]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PictureDetails? Details { get; set; }

    public Picture Copy()
    {
        return new Picture
        {
            Id = Id,
            Order = Order,
            MediaUri = MediaUri,
            Caption = Caption.Copy(),
            Details = (PictureDetails?)Details?.DeepCopy(),
        };
    }

    public static int ComparePictures(Picture a, Picture b)
    {
        return a.Order == b.Order ?
            a.Id.CompareTo(b.Id) :
            a.Order.CompareTo(b.Order);
    }
}
