using AutoMapper;
using GostStorage.Entities;
using GostStorage.Helpers;
using GostStorage.Models.Docs;
using GostStorage.Models.Search;
using GostStorage.Navigations;
using GostStorage.Repositories.Abstract;
using GostStorage.Services.Abstract;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace GostStorage.Services.Concrete;

public class DocumentsService(
    IDocumentsRepository documentsRepository,
    IPrimaryFieldsRepository primaryFieldsRepository,
    IActualFieldsRepository actualFieldsRepository,
    IReferencesRepository referencesRepository,
    IFieldsService fieldsService,
    IFilesRepository filesRepository,
    ISearchRepository searchRepository,
    IMapper mapper,
    IConfiguration configuration)
    : IDocumentsService
{   
    /// <summary>
    /// Добавляет новый документ или обновляет существующий по обозначению.
    /// </summary>
    /// <param name="primaryField">Основные поля документа.</param>
    /// <param name="status">Статус документа.</param>
    /// <returns>Идентификатор документа.</returns>
    public async Task<long> AddDocumentAsync(PrimaryField primaryField, DocumentStatus status)
    {
        primaryField.Designation = TextFormattingHelper.FormatDesignation(primaryField.Designation);
        var doc = await documentsRepository.GetByDesignationAsync(primaryField.Designation);

        if (doc is not null)
        {
            await fieldsService.UpdateAsync(primaryField, doc.Id);
            await ChangeStatusAsync(doc.Id, status);
            return doc.Id;
        }

        var actualField = new ActualField
        {
            Designation = primaryField.Designation,
            LastEditTime = DateTime.UtcNow
        };
        var primaryId = await primaryFieldsRepository.AddAsync(primaryField);
        var actualId = await actualFieldsRepository.AddAsync(actualField);

        doc = new Document
        {
            Designation = primaryField.Designation,
            ActualFieldId = actualId,
            PrimaryFieldId = primaryId,
            Status = status
        };

         var docId = await documentsRepository.AddAsync(doc);

        primaryField.DocId = docId;
        actualField.DocId = docId;

        await primaryFieldsRepository.UpdateAsync(primaryField);
        await actualFieldsRepository.UpdateAsync(actualField);

        var ftsDocument = mapper.Map<SearchDocument>(primaryField);
        ftsDocument.Id = docId;
        var indexModel = new SearchIndexModel { Document = ftsDocument };
        await searchRepository.IndexDocumentAsync(indexModel).ConfigureAwait(false);

        return docId;
    }
    
    /// <summary>
    /// Удаляет документ по идентификатору, включая связанные поля и данные поиска.
    /// </summary>
    /// <param name="id">Идентификатор документа.</param>
    /// <returns>Успешность операции.</returns>
    public async Task<bool> DeleteDocumentAsync(long id)
    {
        var doc = await documentsRepository.GetByIdAsync(id);

        if (doc is null)
        {
            return false;
        }

        await primaryFieldsRepository.DeleteAsync(doc.PrimaryFieldId);
        await primaryFieldsRepository.DeleteAsync(doc.ActualFieldId);

        await documentsRepository.DeleteAsync(id);
        await searchRepository.DeleteDocumentAsync(id);

        return true;
    }
    
    /// <summary>
    /// Изменяет статус документа и обновляет индекс поиска.
    /// </summary>
    /// <param name="id">Идентификатор документа.</param>
    /// <param name="status">Новый статус.</param>
    /// <returns>Результат операции в виде IActionResult.</returns>
    public async Task<IActionResult> ChangeStatusAsync(long id, DocumentStatus status)
    {
        await documentsRepository.UpdateStatusAsync(id, status);
        await searchRepository.ChangeDocumentStatusAsync(id, status);

        return new OkObjectResult("Status changed successfully.");
    }
    /// <summary>
    /// Получает полную информацию о документе по идентификатору, включая ссылки.
    /// </summary>
    /// <param name="id">Идентификатор документа.</param>
    /// <returns>Объект FullDocument или null, если документ не найден.</returns>
    public async Task<FullDocument?> GetDocumentAsync(long id)
    {
        var doc = await documentsRepository.GetDocumentWithFields(id);

        if (doc is null)
        {
            return null;
        }

        var references = await referencesRepository.GetDocumentsByParentIdAsync(id);
        doc.References = references;

        return doc;
    }
    /// <summary>
    /// Получает документ по обозначению.
    /// </summary>
    /// <param name="designation">Обозначение документа.</param>
    /// <returns>Объект Document или null, если документ не найден.</returns>
    public Task<Document?> GetDocumentByDesignationAsync(string  designation)
    {
        return  documentsRepository.GetByDesignationAsync(designation);
    }
    /// <summary>
    /// Возвращает список документов по параметрам поиска.
    /// </summary>
    /// <param name="parameters">Параметры поиска.</param>
    /// <returns>Список документов.</returns>
    public async Task<List<FullDocument>> GetDocumentsAsync(SearchQuery? parameters)
    {
        if (!string.IsNullOrEmpty(parameters?.Text))
        {
            parameters.Text = TextFormattingHelper.FormatDesignation(parameters.Text);
        }

        return await documentsRepository.GetDocumentsWithFields(parameters);
    }
    /// <summary>
    /// Возвращает количество документов по параметрам поиска.
    /// </summary>
    /// <param name="parameters">Параметры поиска.</param>
    /// <returns>Количество документов.</returns>
    public async Task<int> GetDocumentsCountAsync(SearchQuery? parameters)
    {
        if (parameters?.Text is not null)
        {
            parameters.Text = TextFormattingHelper.FormatDesignation(parameters.Text);
        }

        return await documentsRepository.GetCountOfDocumentsAsync(parameters);
    }

    
    /// <summary>
    /// Загружает файл для документа и обновляет ссылку в основных полях.
    /// </summary>
    /// <param name="file">Файл для загрузки.</param>
    /// <param name="docId">Идентификатор документа.</param>
    /// <returns>Успешность операции.</returns>
    public async Task<bool> UploadFileForDocumentAsync(IFormFile file, long docId)
    {
        var filename = await filesRepository.UploadFileAsync(file, docId);

        if (filename is null) return false;

        var bucket = configuration.GetValue<string>("MINIO_BUCKET");

        var doc = await documentsRepository.GetByIdAsync(docId);
        var primary = await primaryFieldsRepository.GetByIdAsync(doc.PrimaryFieldId);
        Log.Logger.Information($"File https://gost-storage.ru/{bucket}/{filename} has been uploaded successfully.");
        primary.DocumentText = $"https://gost-storage.ru/{bucket}/{filename}";
        await primaryFieldsRepository.UpdateAsync(primary);
        return true;
    }
    /// <summary>
    /// Выполняет поиск документов по запросу.
    /// </summary>
    /// <param name="query">Параметры поиска.</param>
    /// <returns>Список документов в формате GeneralDocumentInfoModel.</returns>
    public async Task<List<GeneralDocumentInfoModel>> SearchAsync(SearchQuery query)
    {
        var result = await searchRepository.SearchAsync(query);

        return result.Select(mapper.Map<GeneralDocumentInfoModel>).ToList();
    }
    /// <summary>
    /// Возвращает количество документов по запросу.
    /// </summary>
    /// <param name="query">Параметры поиска.</param>
    /// <returns>Количество документов.</returns>
    public Task<int> SearchCountAsync(SearchQuery query)
    {
        return searchRepository.CountAsync(query);
    }
    /// <summary>
    /// Индексирует все документы для поиска (валидные, отменённые, заменённые).
    /// </summary>
    public async Task IndexAllDocumentsAsync()
    {
        var documents = await documentsRepository.GetDocumentsWithFields(
            new SearchQuery
            {
                SearchFilters = new SearchFilters
                {
                    Status = [DocumentStatus.Valid],
                },
                Limit = await documentsRepository.CountDocumentsWithFields(new SearchQuery
                {
                    SearchFilters = new SearchFilters
                    {
                        Status =[ DocumentStatus.Valid],
                    }
                }),
                Offset = 0
            });
        documents.AddRange(await documentsRepository.GetDocumentsWithFields(
            new SearchQuery
            {
                SearchFilters = new SearchFilters
                {
                    Status =[ DocumentStatus.Canceled],
                },
                Limit = await documentsRepository.CountDocumentsWithFields(new SearchQuery
                {
                    SearchFilters = new SearchFilters
                    {
                        Status = [DocumentStatus.Canceled],
                    }
                }),
                Offset = 0
            }));
        documents.AddRange(await documentsRepository.GetDocumentsWithFields(
            new SearchQuery
            {
                SearchFilters = new SearchFilters
                {
                    Status =[ DocumentStatus.Replaced],
                },
                Limit = await documentsRepository.CountDocumentsWithFields(new SearchQuery
                {
                    SearchFilters = new SearchFilters
                    {
                        Status = [DocumentStatus.Replaced],
                    },
                }),
                Offset = 0
            }));

        foreach (var documnet in documents)
        {
            Log.Logger.Information($"indexing {documnet.Id}");
            await searchRepository.IndexDocumentAsync(new SearchIndexModel
            {
                Document = SearchHelper.SplitFieldsToIndexDocument(documnet.Id, documnet.Primary, documnet.Actual)
            });
        }
    }
}