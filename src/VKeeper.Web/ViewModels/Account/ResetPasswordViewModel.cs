using System.ComponentModel.DataAnnotations;

namespace VKeeper.Web.ViewModels.Account;

public sealed class ResetPasswordViewModel
{
    [Required(ErrorMessage = "Link de redefinição inválido.")]
    public string UserId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Link de redefinição inválido.")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "A nova senha é obrigatória.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "A nova senha deve ter entre {2} e {1} caracteres.")]
    [DataType(DataType.Password)]
    [Display(Name = "Nova senha")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "A confirmação da nova senha é obrigatória.")]
    [DataType(DataType.Password)]
    [Compare(nameof(NewPassword), ErrorMessage = "A nova senha e a confirmação não conferem.")]
    [Display(Name = "Confirmar nova senha")]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}
