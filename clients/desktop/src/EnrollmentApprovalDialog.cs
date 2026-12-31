using System;
using System.Windows.Forms;

namespace RemoteLink {
 // 审批仅绑定本次公开摘要；实际签发由外部受限签发器确认。
 internal sealed class EnrollmentApprovalDialog:Form {
  readonly Func<DateTimeOffset> clock;
  readonly ApprovalDeadline deadline;
  readonly EnrollmentApprovalView view;
  readonly Timer timer=new Timer(){Interval=200};

  public string ProposalId{get;private set;}
  public string RequestDigest{get;private set;}
  public string IdentityFingerprint{get;private set;}
  public bool Approved{get;private set;}

  public EnrollmentApprovalDialog(string proposal,string digest,string fingerprint,
   DateTimeOffset expires,Func<DateTimeOffset> clock=null,bool lab=false){
   if(!CertificateInspection.Hex(proposal,32)||!CertificateInspection.Hex(digest,64)
    ||!CertificateInspection.Hex(fingerprint,64))
    throw new ArgumentException("Invalid enrollment proposal");
   ProposalId=proposal;
   RequestDigest=digest;
   IdentityFingerprint=fingerprint;
   this.clock=clock??(()=>DateTimeOffset.UtcNow);
   deadline=new ApprovalDeadline(expires);
   SuspendLayout();
   view=new EnrollmentApprovalView(this,digest,fingerprint,lab);
   BindEvents();
   ResumeLayout(true);
   UpdateState();
  }

  void BindEvents(){
   view.Confirmed.CheckedChanged+=(sender,args)=>UpdateState();
   timer.Tick+=(sender,args)=>UpdateState();
   view.Approve.Click+=(sender,args)=>Approve();
   view.Reject.Click+=(sender,args)=>Reject();
   FormClosing+=(sender,args)=>OnApprovalClosing();
   Shown+=(sender,args)=>{
    view.Reject.Focus();
    UpdateState();
    timer.Start();
   };
  }

  void UpdateState(){
   view.Render(deadline.Observe(clock()));
  }

  void Approve(){
   var remaining=deadline.Observe(clock());
   view.Render(remaining);
   if(!view.Confirmed.Checked||remaining<=TimeSpan.Zero)return;
   Approved=true;
   DialogResult=DialogResult.OK;
   Close();
  }

  void Reject(){
   Approved=false;
   DialogResult=DialogResult.Cancel;
   Close();
  }

  void OnApprovalClosing(){
   if(!Approved||!view.Confirmed.Checked||deadline.Observe(clock())<=TimeSpan.Zero){
    Approved=false;
    DialogResult=DialogResult.Cancel;
   }
   timer.Stop();
  }

  protected override void Dispose(bool disposing){
   if(disposing)timer.Dispose();
   base.Dispose(disposing);
  }
 }
}
