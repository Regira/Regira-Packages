namespace Regira.Office.Word.Abstractions;

public interface IWordService : IWordCreator, IWordConverter, IWordMerger, IWordTextExtractor, IWordImageExtractor, IWordToImagesService;

[Obsolete("Use IWordService instead. Will be removed in v7.", false)]
public interface IWordManager : IWordService;