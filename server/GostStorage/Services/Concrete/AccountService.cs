using System.Security.Claims;
using GostStorage.Entities;
using GostStorage.Helpers;
using GostStorage.Models.Accounts;
using GostStorage.Navigations;
using GostStorage.Repositories.Abstract;
using GostStorage.Services.Abstract;
using Microsoft.AspNetCore.Mvc;

namespace GostStorage.Services.Concrete;

/// <summary>
/// Сервис для выполнения операций над пользователями
/// </summary>
public class AccountService(IUsersRepository usersRepository, IPasswordHasher passwordHasher) : IAccountService
{   
    /// <summary>
    /// Асинхронно выполняет вход пользователя по логину и паролю
    /// </summary>
    /// <param name="loginModel">Модель данных для входа, содержит имя пользователя и пароль</param>
    /// <returns>
    /// Возвращает <see cref="OkObjectResult"/> c данными пользователя и токеном при успешной аутентификации,
    /// или <see cref="BadRequestObjectResult"/> c указанием поля, в котором произошла ошибка
    /// </returns>
    public async Task<IActionResult> LoginAsync(LoginModel loginModel)
    {
        var user = await usersRepository.GetUserAsync(loginModel.Login);

        if (user is null) return new BadRequestObjectResult(new { Field = nameof(loginModel.Login) });

        var verified = passwordHasher.Verify(loginModel.Password, user.Password!);

        if (!verified) return new BadRequestObjectResult(new { Field = nameof(loginModel.Password) });

        var token = SecurityHelper.GetAuthToken(user);

        return new OkObjectResult(new
        {
            user.Id,
            user.Login,
            user.Name,
            user.OrgName,
            user.OrgBranch,
            user.OrgActivity,
            role = user.Role.ToString(),
            token
        });
    }
    
    /// <summary>
    /// Асинхронно регистрирует пользователя 
    /// </summary>
    /// <param name="registerModel">Модель данных для регистрации, содержит имя пользователя, никнейм и пароль</param>
    /// <returns>
    /// Возвращает <see cref="OkObjectResult"/> с данными зарегистрированного пользователя
    /// В случае если логин занят, возвращается <see cref="ConflictObjectResult"/>
    /// </returns>
    public async Task<IActionResult> RegisterAsync(RegisterModel registerModel)
    {
        var isLoginExist = await usersRepository.IsLoginExistAsync(registerModel.Login);

        if (isLoginExist) return new ConflictObjectResult(new { Field = nameof(registerModel.Login) });

        var user = CreateUser(registerModel, passwordHasher);
        await usersRepository.AddAsync(user);

        var token = SecurityHelper.GetAuthToken(user);

        return new OkObjectResult(new
        {
            user.Id,
            user.Login,
            user.Name,
            user.OrgName,
            user.OrgBranch,
            user.OrgActivity,
            role = user.Role.ToString(),
            token
        });
    }
    
    /// <summary>
    /// Асинхронно выполняет восстановления пароля
    /// </summary>
    /// <param name="passwordRestoreModel">Модель данных для восстановления пароля, содержит новый пароль и логин пользователя</param>
    /// <returns>
    /// Возвращает <see cref="OkResult"/> при успешном изменении пароля, в обратном случае
    /// возвращается <see cref="BadRequestObjectResult"/>
    /// </returns>
    public async Task<IActionResult> RestorePasswordAsync(PasswordRestoreModel passwordRestoreModel)
    {
        var user = await usersRepository.GetUserAsync(passwordRestoreModel.Login);

        if (user is null) return new BadRequestObjectResult(new { Field = nameof(passwordRestoreModel.Login) });

        await usersRepository.UpdatePasswordAsync(user.Id, passwordHasher.Hash(passwordRestoreModel.NewPassword));

        return new OkResult();
    }
    
    /// <summary>
    /// Асинхронно выполняет изменение пароля, в случае отправки неверного старого пароля изменение не происходит
    /// </summary>
    /// <param name="passwordChangeModel">Модель данных для изменения пароля, содержит старый пароль, новый пароль, а
    /// также логин пользователя</param>
    /// <returns>
    /// Возвращает <see cref="OkResult"/> при успешной смене пароля, в случае если старый пароль неверный, то возвращается
    /// <see cref="BadRequestObjectResult"/> с сообщением "Old password is wrong" или при отсутствии пользователя с заданным
    /// Login
    /// </returns>
    public async Task<IActionResult> ChangePasswordAsync(PasswordChangeModel passwordChangeModel)
    {
        var user = await usersRepository.GetUserAsync(passwordChangeModel.Login);

        if (user is null) return new BadRequestObjectResult(new { Field = nameof(passwordChangeModel.Login) });

        if (!passwordHasher.Verify(passwordChangeModel.OldPassword, user.Password!)) return new BadRequestObjectResult("Old password is wrong");

        await usersRepository.UpdatePasswordAsync(user.Id, passwordHasher.Hash(passwordChangeModel.NewPassword));

        return new OkResult();
    }
    
    /// <summary>
    /// Асинхронно возвращает список всех зарегистрированных пользователей
    /// </summary>
    /// <param name="limit">Количество пользователей, которое выгружается за раз</param>
    /// <param name="offset">Количество пользователей, которое пропускается при запросе</param>
    /// <returns>
    /// Возвращается <see cref="OkObjectResult"/> содержащий лист пользователей
    /// </returns>
    public async Task<IActionResult> GetUsersListAsync(int limit, int offset)
    {
        var users = (await usersRepository.GetAllAsync()).Select(user => new
        {
            user.Id,
            user.Name,
            user.Login,
            Role = user.Role.ToString()
        }).OrderBy(x => x.Id);

        return new OkObjectResult(users);
    }
    
    /// <summary>
    /// Асинхронно возвращает информацию о пользователе по переданному id
    /// </summary>
    /// <param name="id">Уникальный идентификатор пользователя</param>
    /// <returns>
    /// Возвращает <see cref="OkObjectResult"/> содержащее следующие поля:
    /// Id, Login, Name, OrgBranch, OrgActivity и OrgName в случае если юзера не существует то возвращается
    /// <see cref="BadRequestObjectResult"/> со следующим текстом: "No user with such id {id}"
    /// </returns>
    public async Task<IActionResult> GetUserInfoAsync(long id)
    {
        var user = await usersRepository.GetUserAsync(id);

        if (user is null) return new BadRequestObjectResult($"No user with such id {id}");

        return new OkObjectResult(new
        {
            user.Id,
            user.Login,
            user.Name,
            user.OrgBranch,
            user.OrgActivity,
            user.OrgName,
            Role = user.Role.ToString()
        });
    }
    
    /// <summary>
    /// Асинхронно выполняет изменение полей пользователя
    /// </summary>
    /// <param name="userSelfEditModel"> модель, содержащая поля для изменения пользователя
    /// <see cref="userSelfEditModel"/></param>
    /// <param name="id">Идентификатор пользователя</param>
    /// <returns>
    /// Возвращает <see cref="OkResult"/> при успешном изменении пользователя, при отсутствии пользователя по заданному
    /// id возвращшается <see cref="BadRequestResult"/> 
    /// </returns>
    public async Task<IActionResult> SelfEditAsync(UserSelfEditModel userSelfEditModel, long id)
    {
        var user = await usersRepository.GetUserAsync(id);

        if (user is null) return new BadRequestResult();

        user.Name = userSelfEditModel.Name ?? user.Name;
        user.OrgName = userSelfEditModel.OrgName ?? user.OrgName;
        user.OrgBranch = userSelfEditModel.OrgBranch ?? user.OrgBranch;
        user.OrgActivity = userSelfEditModel.OrgActivity ?? user.OrgActivity;

        await usersRepository.UpdateAsync(user);

        return new OkResult();
    }
    
    /// <summary>
    /// Асинхронно редактирует пользователя от имени администратора с расширеным функционалом 
    /// </summary>
    /// <param name="userAdminEditModel">Модель, содержащая данные для изменения полей пользователя</param>
    /// <param name="userPrincipal">Модель, содержащая права пользователя, отправившего запрос</param>
    /// <returns>
    /// При отсутствии необходимых прав возвращается <see cref="BadRequestObjectResult"/> с текстом "You don't have permission",
    /// если пользователь не найден, также возвращается <see cref="BadRequestObjectResult"/>, при успешном выполнении
    /// возвращается <see cref="OkResult"/>
    /// </returns>
    public async Task<IActionResult> AdminEditAsync(UserAdminEditModel userAdminEditModel, ClaimsPrincipal userPrincipal)
    {
        var user = await usersRepository.GetUserAsync(userAdminEditModel.Login);

        if (user is null) return new BadRequestObjectResult(new { Field = nameof(userAdminEditModel.Login) });

        if (user.Role != UserRoles.User && userPrincipal.Claims.FirstOrDefault(x => x.Type == ClaimTypes.Role)?.Value != "Heisenberg")
            return new BadRequestObjectResult("You don't have permission");

        user.Name = userAdminEditModel.Name ?? user.Name;
        user.OrgName = userAdminEditModel.OrgName ?? user.OrgName;
        user.OrgBranch = userAdminEditModel.OrgBranch ?? user.OrgBranch;
        user.OrgActivity = userAdminEditModel.OrgActivity ?? user.OrgActivity;

        await usersRepository.UpdateAsync(user);

        return new OkResult();
    }
    
    /// <summary>
    /// Асинхронно изменяет роль пользователя на администратора или обычного пользователя
    /// </summary>
    /// <param name="requestModel">Модель данных для изменения роли пользователя, содержит идентификатор пользователя и флаг IsAdmin</param>
    /// <returns>
    /// Возвращает <see cref="OkResult"/> при успешном изменении роли, в случае если пользователь не найден - 
    /// <see cref="BadRequestObjectResult"/> с сообщением "User with id {UserId} not found"
    /// </returns>
    public async Task<IActionResult> MakeAdminAsync(ChangeUserRoleModel requestModel)
    {
        var user = await usersRepository.GetUserAsync(requestModel.UserId);

        if (user is null) return new BadRequestObjectResult($"User with id {requestModel.UserId} not found");

        user.Role = requestModel.IsAdmin ? UserRoles.Admin : UserRoles.User;

        await usersRepository.UpdateAsync(user);

        return new OkResult();
    }
    
    /// <summary>
    /// Асинхронно возвращает информацию о текущем пользователе по его идентификатору
    /// </summary>
    /// <param name="userId">Уникальный идентификатор пользователя</param>
    /// <returns>
    /// Возвращает <see cref="OkObjectResult"/> с данными пользователя: Id, Login, Name, OrgBranch, OrgActivity, OrgName и Role
    /// </returns>
    public async Task<IActionResult> GetSelfInfoAsync(long userId)
    {
        var user = await usersRepository.GetUserAsync(userId);

        return new OkObjectResult(new
        {
            user.Id,
            user.Login,
            user.Name,
            user.OrgName,
            user.OrgBranch,
            user.OrgActivity,
            Role = user.Role.ToString()
        });
    }
    
    /// <summary>
    /// Создаёт нового пользователя на основе модели регистрации и хеширует пароль
    /// </summary>
    /// <param name="registerModel">Модель данных для регистрации пользователя</param>
    /// <param name="hasher">Сервис для хеширования паролей</param>
    /// <returns>Возвращает новый экземпляр пользователя с заполненными полями</returns>
    private static User CreateUser(RegisterModel registerModel, IPasswordHasher hasher)
    {
        var hashedPassword = hasher.Hash(registerModel.Password);

        return new User
        {
            Login = registerModel.Login,
            Name = registerModel.Name,
            Role = UserRoles.User,
            Password = hashedPassword,
            OrgBranch = registerModel.OrgBranch,
            OrgActivity = registerModel.OrgActivity,
            OrgName = registerModel.OrgName
        };
    }
}