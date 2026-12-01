using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SocialNetwork.Application.Common.Interfaces;
using SocialNetwork.Application.Content.Messaging.DirectMessages;
using System.Globalization;
using System.Text;
namespace SocialNetwork.Api.Controllers;
[ApiController,Authorize,Route("api/direct-messages")]
public sealed class DirectMessagesController(IDirectMessageService messages,ICurrentUser user):ControllerBase
{
 [HttpPost("groups")] public async Task<IActionResult> CreateGroup(CreateGroupConversationRequest request,CancellationToken ct){var group=await messages.CreateGroupAsync(user.UserId,request,ct);return CreatedAtAction(nameof(GetGroup),new{id=group.Id},group);}
 [HttpGet("groups/{id:guid}")] public async Task<IActionResult> GetGroup(Guid id,CancellationToken ct)=>Ok(await messages.GetGroupAsync(user.UserId,id,ct));
 [HttpPut("groups/{id:guid}")] public async Task<IActionResult> RenameGroup(Guid id,RenameGroupConversationRequest request,CancellationToken ct)=>Ok(await messages.RenameGroupAsync(user.UserId,id,request.Name,ct));
 [HttpPost("groups/{id:guid}/members")] public async Task<IActionResult> AddGroupMembers(Guid id,AddGroupMembersRequest request,CancellationToken ct)=>Ok(await messages.AddGroupMembersAsync(user.UserId,id,request.MemberIds,ct));
 [HttpDelete("groups/{id:guid}/members/{memberId:guid}")] public async Task<IActionResult> RemoveGroupMember(Guid id,Guid memberId,CancellationToken ct){await messages.RemoveGroupMemberAsync(user.UserId,id,memberId,ct);return NoContent();}
 [HttpPost("groups/{id:guid}/leave")] public async Task<IActionResult> LeaveGroup(Guid id,CancellationToken ct){await messages.LeaveGroupAsync(user.UserId,id,ct);return NoContent();}
 [HttpPut("groups/{id:guid}/members/{memberId:guid}/role")] public async Task<IActionResult> SetGroupRole(Guid id,Guid memberId,SetGroupMemberRoleRequest request,CancellationToken ct){await messages.SetGroupMemberRoleAsync(user.UserId,id,memberId,request.Role,ct);return NoContent();}
 [HttpPost("conversations/{otherUserId:guid}")] public async Task<IActionResult> GetOrCreate(Guid otherUserId,CancellationToken ct)=>Ok(new { conversationId=await messages.GetOrCreateConversationAsync(user.UserId,otherUserId,ct) });
 [HttpGet("conversations")] public async Task<IActionResult> List(CancellationToken ct)=>Ok(await messages.ListConversationsAsync(user.UserId,ct));
 [HttpGet("conversations/{id:guid}")] public async Task<IActionResult> GetConversation(Guid id,CancellationToken ct)=>Ok(await messages.GetConversationAsync(user.UserId,id,ct));
 [HttpGet("conversations/{id:guid}/messages")] public async Task<IActionResult> History(Guid id,[FromQuery]string? before,[FromQuery]int limit=50,CancellationToken ct=default){DateTime? time=null;Guid? mid=null;if(before!=null){try{var p=Encoding.UTF8.GetString(Convert.FromBase64String(before)).Split('|',2);time=DateTime.Parse(p[0],null,DateTimeStyles.RoundtripKind);mid=Guid.Parse(p[1]);}catch{return BadRequest(new{message="Invalid cursor."});}}return Ok(await messages.HistoryAsync(user.UserId,id,time,mid,limit,ct));}
 [HttpPost("conversations/{id:guid}/messages")] public async Task<IActionResult> Send(Guid id,SendDirectMessageRequest r,CancellationToken ct)=>Ok(await messages.SendAsync(user.UserId,id,r.Content,ct));
 [HttpPut("messages/{id:guid}")] public async Task<IActionResult> Edit(Guid id,EditDirectMessageRequest r,CancellationToken ct)=>Ok(await messages.EditAsync(user.UserId,id,r.Content,ct));
 [HttpDelete("messages/{id:guid}")] public async Task<IActionResult> Delete(Guid id,CancellationToken ct){await messages.DeleteAsync(user.UserId,id,ct);return NoContent();}
 [HttpPut("conversations/{id:guid}/read")] public async Task<IActionResult> Read(Guid id,CancellationToken ct)=>Ok(new{previousUnreadCount=await messages.MarkReadAsync(user.UserId,id,ct)});
}
