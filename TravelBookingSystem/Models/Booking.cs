
using System.ComponentModel.DataAnnotations;

namespace TravelBookingSystem.Models;

public class Booking
{
    public int Id { get; set; }

    [Required]
    [MaxLength(50)]
    public string BookingNumber { get; set; } = string.Empty;

    [Required]
    [MaxLength(255)]
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public int TravelId { get; set; }
    public Travel Travel { get; set; } = null!;

    public decimal TotalPrice { get; set; }

    public BookingStatus Status { get; set; }
        = BookingStatus.Pending;

    public DateTime CreatedAt { get; set; }
        = DateTime.UtcNow;

    public ICollection<Traveller> Travellers { get; set; }
        = new List<Traveller>();

    [Range(1, 100)]
    public int PersonCount { get; set; }
}
