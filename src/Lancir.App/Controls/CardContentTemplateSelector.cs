using System.Windows;
using System.Windows.Controls;
using Lancir.App.ViewModels;

namespace Lancir.App.Controls;

/// <summary>Picks the content template for a details-panel card by its id: the resource "Card.{id}".</summary>
public sealed class CardContentTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container)
    {
        var id = item switch
        {
            DetailCardViewModel card => card.Id,
            _ => null,
        };
        if (id is null)
        {
            return null;
        }

        var key = $"Card.{id}";
        return (container as FrameworkElement)?.TryFindResource(key) as DataTemplate
               ?? Application.Current.TryFindResource(key) as DataTemplate;
    }
}
