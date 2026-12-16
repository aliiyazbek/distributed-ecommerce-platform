using FluentValidation;
using Modules.Products.Contracts;
using Modules.Products.Validation;

namespace Modules.Products.Validators;

public class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Product name is required.");
        RuleFor(x => x.Price).GreaterThan(0).WithMessage("Price must be greater than zero.");
        RuleFor(x => x.Category).NotEmpty().WithMessage("Category is required.");
        
        // NEW: Ensure stock initialization is valid
        RuleFor(x => x.AvailableQuantity)
            .GreaterThanOrEqualTo(0)
            .WithMessage("Available quantity cannot be negative.");
            
        RuleFor(x => x.Image).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("A product image is required.")
            .Must(image => ProductImage.IsValid(image!)).WithMessage(ProductImage.ValidationMessage);
    }
}
