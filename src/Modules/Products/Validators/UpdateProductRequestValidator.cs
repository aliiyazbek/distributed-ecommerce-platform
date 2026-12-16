using FluentValidation;
using Modules.Products.Contracts;
using Modules.Products.Validation;

namespace Modules.Products.Validators;

public class UpdateProductRequestValidator : AbstractValidator<UpdateProductRequest>
{
    public UpdateProductRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Product name is required.");
        RuleFor(x => x.Price).GreaterThan(0).WithMessage("Price must be greater than zero.");
        RuleFor(x => x.Category).NotEmpty().WithMessage("Category is required.");
        RuleFor(x => x.Image).Must(image => image == null || ProductImage.IsValid(image))
            .WithMessage(ProductImage.ValidationMessage);
    }
}
