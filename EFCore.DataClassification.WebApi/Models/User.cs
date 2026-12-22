using EFCore.DataClassification.Attributes;
using EFCore.DataClassification.Models;

namespace EFCore.DataClassification.WebApi.Models {
    public class User {

        public int Id { get; set; }


        public string UserName { get; set; } = string.Empty;

        [DataClassification("Confidential", "Home Address", SensitivityRank.Medium)]
        public string Adress { get; set; } = string.Empty;

     
        [DataClassification("Confidential", "Email Address", SensitivityRank.High)]
        public string? Email { get; set; }

        [DataClassification("Confidential", "Phone Number", SensitivityRank.High)]
        public string PhoneNumber { get; set; } = string.Empty;

       
        public string AccountStatus { get; set; } = "Active";
        
        public ICollection<Game> Games { get; set; } = new List<Game>();


        public int? AdminId { get; set; }
        
        public Admin? Admin { get; set; }

        public DateTime? LastPasswordChangeUtc { get; set; }

        public bool IsActive { get; set; } = true;
    }
}
