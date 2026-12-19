using System.Text;
using Microsoft.EntityFrameworkCore;
using SocialNetwork.Application.Common.Exceptions;
using SocialNetwork.Application.Common.Realtime;
using SocialNetwork.Application.Content.Messaging.DirectMessages;
using SocialNetwork.Domain.Messaging.Entities;
using SocialNetwork.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using SocialNetwork.Application.Notifications;

namespace SocialNetwork.Infrastructure.Messaging;

public sealed class DirectMessageService(AppDbContext db, IRealtimeEventPublisher realtime, IRealtimeAccessRevoker? accessRevoker = null, IOptions<GroupConversationOptions>? groupOptions = null, INotificationService? notifications = null) : IDirectMessageService
{
 private int MaxGroupMembers => Math.Clamp(groupOptions?.Value.MaxMembers ?? 50, 2, 200);
 public async Task<Guid> GetOrCreateConversationAsync(Guid userId, Guid otherUserId, CancellationToken ct)
 {
  if (userId == otherUserId) throw new BusinessRuleException("A private conversation requires two different users.");
  await EnsureUserCanMessageAsync(userId, ct);
  await EnsureUserCanMessageAsync(otherUserId, ct);
  await EnsureUnblockedAsync(userId, otherUserId, ct);
  var (a,b)=Order(userId,otherUserId); var key=$"{a:N}:{b:N}";
  var found=await db.Conversations.AsNoTracking().Where(x=>x.DirectPairKey==key).Select(x=>x.Id).SingleOrDefaultAsync(ct);
  if(found!=Guid.Empty) return found;
  var entity=new Conversation { Type="DIRECT", DirectPairKey=key };
  entity.Members.Add(new ConversationMember { UserId=a }); entity.Members.Add(new ConversationMember { UserId=b });
  db.Conversations.Add(entity);
  try { await db.SaveChangesAsync(ct); return entity.Id; }
  catch (DbUpdateException) { db.ChangeTracker.Clear(); return await db.Conversations.AsNoTracking().Where(x=>x.DirectPairKey==key).Select(x=>x.Id).SingleAsync(ct); }
 }
 public async Task<IReadOnlyList<DirectConversationSummary>> ListConversationsAsync(Guid userId,CancellationToken ct)
 {
  return await BuildConversationMembers(userId)
   .OrderByDescending(m=>m.Conversation.LastMessageAt??DateTime.MinValue)
   .Select(m=>new DirectConversationSummary(m.ConversationId,
    m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.UserId).FirstOrDefault():Guid.Empty,
    m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.User.Username).FirstOrDefault()??string.Empty:m.Conversation.Name??"Group",
    m.Conversation.Messages.OrderByDescending(message=>message.CreatedAt).Select(message=>message.DeletedAt==null?message.Content:"Message deleted").FirstOrDefault(),
    m.Conversation.LastMessageAt,
    m.Conversation.Messages.Count(message=>message.SenderId!=userId&&message.CreatedAt>(m.LastReadAt??DateTime.MinValue)),
     m.Conversation.Type,m.Conversation.Name,m.Conversation.Members.Count,
     m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.User.Profile!=null&&other.User.Profile.DisplayName!=null&&other.User.Profile.DisplayName.Trim()!=""?other.User.Profile.DisplayName.Trim():null).FirstOrDefault():null))
   .ToArrayAsync(ct);
 }
 public async Task<DirectConversationSummary> GetConversationAsync(Guid userId,Guid conversationId,CancellationToken ct) =>
  await BuildConversationMembers(userId).Where(m=>m.ConversationId==conversationId)
   .Select(m=>new DirectConversationSummary(m.ConversationId,
    m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.UserId).FirstOrDefault():Guid.Empty,
    m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.User.Username).FirstOrDefault()??string.Empty:m.Conversation.Name??"Group",
    m.Conversation.Messages.OrderByDescending(message=>message.CreatedAt).Select(message=>message.DeletedAt==null?message.Content:"Message deleted").FirstOrDefault(),
    m.Conversation.LastMessageAt,
    m.Conversation.Messages.Count(message=>message.SenderId!=userId&&message.CreatedAt>(m.LastReadAt??DateTime.MinValue)),
    m.Conversation.Type,m.Conversation.Name,m.Conversation.Members.Count,
    m.Conversation.Type=="DIRECT"?m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.User.Profile!=null&&other.User.Profile.DisplayName!=null&&other.User.Profile.DisplayName.Trim()!=""?other.User.Profile.DisplayName.Trim():null).FirstOrDefault():null))
   .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Conversation",conversationId);

 private IQueryable<ConversationMember> BuildConversationMembers(Guid userId) => db.ConversationMembers.AsNoTracking()
   .Where(m=>m.UserId==userId&& (m.Conversation.Type!="DIRECT" || !db.UserBlocks.Any(b=>
    (b.BlockerId==userId&&b.BlockedId==m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.UserId).FirstOrDefault())
    || (b.BlockedId==userId&&b.BlockerId==m.Conversation.Members.Where(other=>other.UserId!=userId).Select(other=>other.UserId).FirstOrDefault()))));
 public async Task<DirectMessagePage> HistoryAsync(Guid userId,Guid conversationId,DateTime? before,Guid? beforeId,int limit,CancellationToken ct)
 {
  await RequireMember(userId,conversationId,ct); limit=Math.Clamp(limit,1,100);
  var q=db.DirectMessages.AsNoTracking().Where(x=>x.ConversationId==conversationId);
  if(before.HasValue&&beforeId.HasValue) q=q.Where(x=>x.CreatedAt<before||x.CreatedAt==before&&x.Id.CompareTo(beforeId.Value)<0);
  var rows=await q.Include(x=>x.Sender).ThenInclude(x=>x.Profile).OrderByDescending(x=>x.CreatedAt).ThenByDescending(x=>x.Id).Take(limit+1).ToListAsync(ct); var more=rows.Count>limit;if(more)rows.RemoveAt(rows.Count-1);
  var items=rows.Select(Map).ToArray(); var cursor=more?Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rows[^1].CreatedAt:O}|{rows[^1].Id}")):null; return new(items,cursor);
 }
 public async Task<DirectMessageDto> SendAsync(Guid userId,Guid conversationId,string content,CancellationToken ct)
 {
  content=content.Trim(); if(content.Length is <1 or >5000) throw new ValidationException(new Dictionary<string,string[]>{{"content",["Message content must contain 1 to 5000 characters."]}});
  await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
  await LockConversationAsync(conversationId,ct);
  await RequireMember(userId,conversationId,ct);
  var now=DateTime.UtcNow;
  var m=new DirectMessage{ConversationId=conversationId,SenderId=userId,Content=content,CreatedAt=now};
  db.DirectMessages.Add(m);
  var conv=await db.Conversations.SingleAsync(x=>x.Id==conversationId,ct);
  conv.LastMessageAt=now;
  await db.SaveChangesAsync(ct);
  var sender=await db.Users.AsNoTracking().Where(x=>x.Id==userId)
   .Select(x=>new { x.Username, Name=x.Profile!=null&&x.Profile.DisplayName!=null&&x.Profile.DisplayName.Trim()!=""?x.Profile.DisplayName.Trim():x.Username })
   .SingleAsync(ct);
  var recipients=await Recipients(conversationId,ct);
  await Emit(conv.Type=="GROUP"?"GroupMessageReceived":"DirectMessageCreated",conversationId,m.Id,userId,content,recipients,ct,sender.Name,sender.Username,now);
  await db.SaveChangesAsync(ct);
  if(tx is not null) await tx.CommitAsync(ct);
  return await db.DirectMessages.AsNoTracking().Where(x=>x.Id==m.Id).Include(x=>x.Sender).ThenInclude(x=>x.Profile).Select(x=>Map(x)).SingleAsync(ct);
 }
 public async Task<DirectMessageDto> EditAsync(Guid userId,Guid messageId,string content,CancellationToken ct)
 {
  content=content.Trim();if(content.Length is <1 or >5000)throw new ValidationException(new Dictionary<string,string[]>{{"content",["Message content must contain 1 to 5000 characters."]}});
  await using var tx = await db.Database.BeginTransactionAsync(ct);
  var m=await db.DirectMessages.Include(x=>x.Sender).ThenInclude(x=>x.Profile).SingleOrDefaultAsync(x=>x.Id==messageId,ct)??throw new NotFoundException("Message",messageId);await LockConversationAsync(m.ConversationId,ct);await RequireMember(userId,m.ConversationId,ct);if(m.SenderId!=userId)throw new ForbiddenException("Only the message author can edit this message.");if(m.DeletedAt!=null)throw new BusinessRuleException("Deleted messages cannot be edited.");m.Content=content;m.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync(ct);var ids=await Recipients(m.ConversationId,ct);await Emit(await IsGroupAsync(m.ConversationId,ct)?"GroupMessageUpdated":"DirectMessageUpdated",m.ConversationId,m.Id,userId,content,ids,ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Map(m);
 }
 public async Task DeleteAsync(Guid userId,Guid messageId,CancellationToken ct)
 {
  await using var tx = await db.Database.BeginTransactionAsync(ct);
  var m=await db.DirectMessages.SingleOrDefaultAsync(x=>x.Id==messageId,ct)??throw new NotFoundException("Message",messageId);await LockConversationAsync(m.ConversationId,ct);await db.Entry(m).ReloadAsync(ct);await RequireMember(userId,m.ConversationId,ct);var membership=await db.ConversationMembers.AsNoTracking().SingleAsync(x=>x.UserId==userId&&x.ConversationId==m.ConversationId,ct);var group=await IsGroupAsync(m.ConversationId,ct);if(m.SenderId!=userId && !(group&&(membership.Role is "OWNER" or "ADMIN")))throw new ForbiddenException("Only the message author or group administrators can delete this message.");if(m.DeletedAt!=null)return;var now=DateTime.UtcNow;var createdUtc=DateTime.SpecifyKind(m.CreatedAt,DateTimeKind.Utc);if(!group&&createdUtc.AddMinutes(15)<=now)throw new BusinessRuleException("Direct messages can only be deleted within 15 minutes of sending.");m.Content=null;m.DeletedAt=now;await db.SaveChangesAsync(ct);await Emit(group?"GroupMessageDeleted":"DirectMessageDeleted",m.ConversationId,m.Id,userId,null,await Recipients(m.ConversationId,ct),ct);
  await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
 }
 public async Task<int> MarkReadAsync(Guid userId,Guid conversationId,CancellationToken ct)
 {
  await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
  await LockConversationAsync(conversationId,ct);
  await RequireMember(userId,conversationId,ct);
  var member=await db.ConversationMembers.SingleAsync(x=>x.UserId==userId&&x.ConversationId==conversationId,ct);
  var count=await db.DirectMessages.CountAsync(x=>x.ConversationId==conversationId&&x.SenderId!=userId&&x.CreatedAt>(member.LastReadAt??DateTime.MinValue),ct);
  member.LastReadAt=DateTime.UtcNow;
  await db.SaveChangesAsync(ct);
  await Emit(await IsGroupAsync(conversationId,ct)?"GroupReadStateChanged":"DirectReadStateUpdated",conversationId,null,userId,null,await Recipients(conversationId,ct),ct);
  await db.SaveChangesAsync(ct);
  if(tx is not null) await tx.CommitAsync(ct);
  return count;
 }
 public async Task<GroupConversationDto> CreateGroupAsync(Guid userId,CreateGroupConversationRequest request,CancellationToken ct)
 {
  var name=NormalizeName(request.Name);var ids=(request.MemberIds??[]).Append(userId).Distinct().ToArray();
  if(ids.Length>MaxGroupMembers)throw new BusinessRuleException($"A group can contain at most {MaxGroupMembers} members.");
  if(await db.Users.CountAsync(x=>ids.Contains(x.Id),ct)!=ids.Length)throw new ValidationException(new Dictionary<string,string[]>{{"memberIds",["One or more users do not exist."]}});
  if((request.MemberIds??[]).Distinct().Count()!=(request.MemberIds?.Count??0))throw new ValidationException(new Dictionary<string,string[]>{{"memberIds",["Member IDs must be unique."]}});await using var tx=await db.Database.BeginTransactionAsync(ct);var group=new Conversation{Type="GROUP",Name=name};group.Members.Add(new ConversationMember{UserId=userId,Role="OWNER"});foreach(var id in ids.Where(x=>x!=userId))group.Members.Add(new ConversationMember{UserId=id});db.Conversations.Add(group);await db.SaveChangesAsync(ct);
  if(notifications is not null)foreach(var memberId in ids.Where(x=>x!=userId))await notifications.QueueAsync(memberId,userId,"GROUP_MEMBER_ADDED","You were added to a group",null,"GROUP_CONVERSATION",group.Id,$"group-added:{group.Id}:{memberId}:{group.CreatedAt.Ticks}",ct);
  await Emit("GroupConversationCreated",group.Id,null,userId,name,ids.ToList(),ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return await GetGroupAsync(userId,group.Id,ct);
 }
 public async Task<GroupConversationDto> GetGroupAsync(Guid userId,Guid conversationId,CancellationToken ct)
 { await RequireGroupMember(userId,conversationId,ct);return await MapGroupAsync(conversationId,ct); }
 public async Task<GroupConversationDto> RenameGroupAsync(Guid userId,Guid conversationId,string name,CancellationToken ct)
 { name=NormalizeName(name);await using var tx=await db.Database.BeginTransactionAsync(ct);await LockGroupAsync(conversationId,ct);await RequireGroupManager(userId,conversationId,ct);var group=await GetGroupEntity(conversationId,ct);group.Name=name;group.UpdatedAt=DateTime.UtcNow;await db.SaveChangesAsync(ct);await Emit("GroupConversationRenamed",conversationId,null,userId,name,await Recipients(conversationId,ct),ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return await MapGroupAsync(conversationId,ct); }
 public async Task<GroupConversationDto> AddGroupMembersAsync(Guid userId,Guid conversationId,IReadOnlyList<Guid> memberIds,CancellationToken ct)
 { await using var tx=await db.Database.BeginTransactionAsync(ct);await LockGroupAsync(conversationId,ct);await RequireGroupManager(userId,conversationId,ct);var ids=(memberIds??[]).Distinct().ToArray();if(ids.Length!=(memberIds?.Count??0))throw new ValidationException(new Dictionary<string,string[]>{{"memberIds",["Member IDs must be unique."]}});var exists=await db.ConversationMembers.Where(x=>x.ConversationId==conversationId).Select(x=>x.UserId).ToArrayAsync(ct);if(ids.Any(exists.Contains))throw new ConflictException("One or more users are already group members.");if(exists.Length+ids.Length>MaxGroupMembers)throw new BusinessRuleException($"A group can contain at most {MaxGroupMembers} members.");if(await db.Users.CountAsync(x=>ids.Contains(x.Id),ct)!=ids.Length)throw new ValidationException(new Dictionary<string,string[]>{{"memberIds",["One or more users do not exist."]}});foreach(var id in ids)db.ConversationMembers.Add(new ConversationMember{ConversationId=conversationId,UserId=id});await db.SaveChangesAsync(ct);if(notifications is not null)foreach(var id in ids)await notifications.QueueAsync(id,userId,"GROUP_MEMBER_ADDED","You were added to a group",null,"GROUP_CONVERSATION",conversationId,$"group-added:{conversationId}:{id}:{DateTime.UtcNow.Ticks}",ct);await Emit("GroupMemberAdded",conversationId,null,userId,string.Join(',',ids),await Recipients(conversationId,ct),ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return await MapGroupAsync(conversationId,ct); }
 public async Task RemoveGroupMemberAsync(Guid userId,Guid conversationId,Guid memberId,CancellationToken ct)
 { await using var tx=await db.Database.BeginTransactionAsync(ct);await LockGroupAsync(conversationId,ct);if(userId==memberId){var self=await RequireGroupMember(userId,conversationId,ct);if(self.Role=="OWNER")throw new BusinessRuleException("Transfer ownership before leaving the group.");db.ConversationMembers.Remove(self);await db.SaveChangesAsync(ct);var recipients=await Recipients(conversationId,ct);await Emit("GroupMemberLeft",conversationId,null,userId,null,recipients,ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);if(accessRevoker is not null)await accessRevoker.RevokeUserResourceAsync(userId,"DIRECT_CONVERSATION",conversationId,ct);return;}var actor=await RequireGroupManager(userId,conversationId,ct);var target=await db.ConversationMembers.SingleOrDefaultAsync(x=>x.ConversationId==conversationId&&x.UserId==memberId,ct)??throw new NotFoundException("Group member",memberId);if(target.Role=="OWNER"||actor.Role=="ADMIN"&&target.Role!="MEMBER")throw new ForbiddenException("Only the owner can remove another administrator.");db.ConversationMembers.Remove(target);await db.SaveChangesAsync(ct);if(notifications is not null)await notifications.QueueAsync(memberId,userId,"GROUP_MEMBER_REMOVED","You were removed from a group",null,"GROUP_CONVERSATION",conversationId,$"group-removed:{conversationId}:{memberId}:{DateTime.UtcNow.Ticks}",ct);var currentRecipients=await Recipients(conversationId,ct);await Emit("GroupMemberRemoved",conversationId,null,userId,memberId.ToString(),currentRecipients,ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);if(accessRevoker is not null)await accessRevoker.RevokeUserResourceAsync(memberId,"DIRECT_CONVERSATION",conversationId,ct); }
 public async Task LeaveGroupAsync(Guid userId,Guid conversationId,CancellationToken ct)
 { await using var tx=await db.Database.BeginTransactionAsync(ct);await LockGroupAsync(conversationId,ct);var member=await db.ConversationMembers.SingleOrDefaultAsync(x=>x.ConversationId==conversationId&&x.UserId==userId,ct)??throw new NotFoundException("Conversation",conversationId);if(member.Role=="OWNER")throw new BusinessRuleException("Transfer ownership before leaving the group.");db.ConversationMembers.Remove(member);await db.SaveChangesAsync(ct);var recipients=await Recipients(conversationId,ct);await Emit("GroupMemberLeft",conversationId,null,userId,null,recipients,ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);if(accessRevoker is not null)await accessRevoker.RevokeUserResourceAsync(userId,"DIRECT_CONVERSATION",conversationId,ct); }
 public async Task SetGroupMemberRoleAsync(Guid userId,Guid conversationId,Guid memberId,string? role,CancellationToken ct)
 { if(string.IsNullOrWhiteSpace(role))throw new ValidationException(new Dictionary<string,string[]>{{"role",["Role must be OWNER, ADMIN, or MEMBER."]}});role=role.Trim().ToUpperInvariant();if(role is not("OWNER" or "ADMIN" or "MEMBER"))throw new ValidationException(new Dictionary<string,string[]>{{"role",["Role must be OWNER, ADMIN, or MEMBER."]}});await using var tx=await db.Database.BeginTransactionAsync(ct);await LockGroupAsync(conversationId,ct);var actor=await RequireGroupMember(userId,conversationId,ct);if(actor.Role!="OWNER")throw new ForbiddenException("Only the owner can change group roles.");var target=await db.ConversationMembers.SingleOrDefaultAsync(x=>x.ConversationId==conversationId&&x.UserId==memberId,ct)??throw new NotFoundException("Group member",memberId);var oldRole=target.Role;if(role=="OWNER"){actor.Role="ADMIN";target.Role="OWNER";}else{if(target.Role=="OWNER")throw new BusinessRuleException("Transfer ownership by assigning OWNER to another member.");target.Role=role;}await db.SaveChangesAsync(ct);if(notifications is not null&&oldRole!=target.Role)await notifications.QueueAsync(memberId,userId,"GROUP_MEMBER_ROLE_CHANGED","Your group role changed",$"Your role is now {target.Role}.","GROUP_CONVERSATION",conversationId,$"group-role:{conversationId}:{memberId}:{oldRole}:{target.Role}",ct);await Emit("GroupMemberRoleChanged",conversationId,null,userId,$"{memberId:N}:{role}",await Recipients(conversationId,ct),ct);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct); }
 private async Task<Conversation> GetGroupEntity(Guid id,CancellationToken ct)=>await db.Conversations.SingleOrDefaultAsync(x=>x.Id==id&&x.Type=="GROUP",ct)??throw new NotFoundException("Group conversation",id);
 private async Task<ConversationMember> RequireGroupMember(Guid userId,Guid id,CancellationToken ct)=>await db.ConversationMembers.Include(x=>x.Conversation).SingleOrDefaultAsync(x=>x.ConversationId==id&&x.UserId==userId&&x.Conversation.Type=="GROUP",ct)??throw new NotFoundException("Group conversation",id);
 private async Task<ConversationMember> RequireGroupManager(Guid userId,Guid id,CancellationToken ct){var member=await RequireGroupMember(userId,id,ct);if(member.Role is not("OWNER" or "ADMIN"))throw new ForbiddenException("Only group owners and admins can perform this action.");return member;}
 private async Task<GroupConversationDto> MapGroupAsync(Guid id,CancellationToken ct){var group=await db.Conversations.AsNoTracking().Where(x=>x.Id==id&&x.Type=="GROUP").Select(x=>new{x.Id,x.Name,x.CreatedAt,OwnerId=x.Members.Where(m=>m.Role=="OWNER").Select(m=>m.UserId).FirstOrDefault(),Members=x.Members.OrderBy(m=>m.JoinedAt).Select(m=>new GroupMemberDto(m.UserId,m.User.Username,m.User.Profile!=null?m.User.Profile.DisplayName:null,m.Role,m.JoinedAt)).ToArray()}).SingleOrDefaultAsync(ct)??throw new NotFoundException("Group conversation",id);return new(group.Id,group.Name??string.Empty,group.OwnerId,group.CreatedAt,group.Members);}
 private async Task LockGroupAsync(Guid id,CancellationToken ct){_ = await db.Conversations.FromSqlInterpolated($"SELECT * FROM \"Conversations\" WHERE \"Id\" = {id} AND \"Type\" = 'GROUP' FOR UPDATE").SingleOrDefaultAsync(ct)??throw new NotFoundException("Group conversation",id);}
 private async Task LockConversationAsync(Guid id,CancellationToken ct){if(!db.Database.IsRelational()){if(!await db.Conversations.AnyAsync(x=>x.Id==id,ct))throw new NotFoundException("Conversation",id);return;}_ = await db.Conversations.FromSqlInterpolated($"SELECT * FROM \"Conversations\" WHERE \"Id\" = {id} FOR UPDATE").SingleOrDefaultAsync(ct)??throw new NotFoundException("Conversation",id);}
 private static string NormalizeName(string? value){var name=value?.Trim()??string.Empty;if(name.Length is <1 or >100)throw new ValidationException(new Dictionary<string,string[]>{{"name",["Name must contain 1 to 100 characters."]}});return name;}
 private Task<bool> IsGroupAsync(Guid id,CancellationToken ct)=>db.Conversations.AsNoTracking().AnyAsync(x=>x.Id==id&&x.Type=="GROUP",ct);
 private async Task RequireMember(Guid userId,Guid conversationId,CancellationToken ct)
 {
  var type=await db.Conversations.Where(x=>x.Id==conversationId).Select(x=>x.Type).SingleOrDefaultAsync(ct);
  if(type is null||!await db.ConversationMembers.AnyAsync(x=>x.UserId==userId&&x.ConversationId==conversationId,ct))throw new NotFoundException("Conversation",conversationId);
  await EnsureUserCanMessageAsync(userId,ct);
  if(type=="DIRECT")
  {
   var other=await db.ConversationMembers.Where(x=>x.ConversationId==conversationId&&x.UserId!=userId).Select(x=>x.UserId).SingleOrDefaultAsync(ct);
   if(other==Guid.Empty)throw new NotFoundException("Conversation",conversationId);
   await EnsureUserCanMessageAsync(other,ct);
   await EnsureUnblockedAsync(userId,other,ct);
  }
 }
 private async Task EnsureUserCanMessageAsync(Guid userId,CancellationToken ct)
 {
  if(!await db.Users.AnyAsync(x=>x.Id==userId&&x.IsActive&&(x.SuspendedUntil==null||x.SuspendedUntil<=DateTime.UtcNow),ct))
   throw new ForbiddenException("This account cannot use conversations.");
 }
 private async Task EnsureUnblockedAsync(Guid userId,Guid otherUserId,CancellationToken ct)
 {
  if(await db.UserBlocks.AnyAsync(x=>(x.BlockerId==userId&&x.BlockedId==otherUserId)||(x.BlockerId==otherUserId&&x.BlockedId==userId),ct))
   throw new NotFoundException("Conversation",Guid.Empty);
 }
 private Task<List<Guid>> Recipients(Guid id,CancellationToken ct)=>db.ConversationMembers.Where(x=>x.ConversationId==id).Select(x=>x.UserId).ToListAsync(ct);
 private Task Emit(string type,Guid cid,Guid? mid,Guid actor,string? content,List<Guid> ids,CancellationToken ct,string? senderName=null,string? senderUsername=null,DateTime? createdAt=null)
 {
  var payload=new Dictionary<string,object?>{{"conversationId",cid},{"messageId",mid},{"id",mid},{"senderId",actor},{"content",content}};
  if(senderName is not null)payload["senderName"]=senderName;
  if(senderUsername is not null)payload["senderUsername"]=senderUsername;
  if(createdAt is not null)payload["createdAt"]=createdAt;
  return realtime.EnqueueDurableAsync(new(new RealtimeEvent(Guid.NewGuid(),type,1,DateTime.UtcNow,null,"DIRECT_CONVERSATION",cid.ToString(),payload),ids,true),ct);
 }
 private static (Guid,Guid) Order(Guid a,Guid b)=>string.CompareOrdinal(a.ToString("N"),b.ToString("N"))<0?(a,b):(b,a);
 private static DirectMessageDto Map(DirectMessage x)=>new(x.Id,x.ConversationId,x.SenderId,x.Sender.Username,x.Content,x.CreatedAt,x.UpdatedAt,x.DeletedAt,
  string.IsNullOrWhiteSpace(x.Sender.Profile?.DisplayName)?x.Sender.Username:x.Sender.Profile.DisplayName.Trim());
}
